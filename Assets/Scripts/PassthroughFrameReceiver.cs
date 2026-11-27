//using System;
//using System.Net;
//using System.Net.Sockets;
//using System.Threading;
//using UnityEngine;
//using StbImageSharp;

//[DisallowMultipleComponent]
//public sealed class PassthroughFrameReceiver : MonoBehaviour
//{
//    public int listenPort = 5057;
//    [Tooltip("The Quad_PV renderer under the billboard.")]
//    public Renderer targetRenderer;
//    [Tooltip("Flip the image vertically if it shows upside down.")]
//    public bool flipVertical = false;
//    public bool logStatus = true;

//    private UdpClient udp;
//    private Thread thread;
//    private volatile bool running;
//    private readonly object frameLock = new object();
//    private byte[] latestJpeg;
//    private Texture2D texture;
//    private bool materialConfigured;
//    private int framesShown;
//    private float nextLogTime;

//    // reassembly state (receive thread only)
//    private uint currentFrame;
//    private bool hasFrame;
//    private byte[][] parts;
//    private int expected;
//    private int received;

//    public bool stereo = true;
//    public Material stereoMaterial;

//    //private Texture2D scratch;
//    //private Material activeMaterial;
//    //private int decodeFailures;
//    //private Texture2D NewTex()
//    //{
//    //    var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
//    //    t.wrapMode = TextureWrapMode.Clamp;
//    //    t.filterMode = FilterMode.Bilinear;
//    //    return t;
//    //}
//    //private readonly Texture2D[] ring = new Texture2D[3];
//    //private int ringWrite;
//    //private Texture2D pending;     // decoded last Update, shown this Update
//    //private Material activeMaterial;
//    //private int decodeFailures, blankFrames;

//    private Thread decodeThread;
//    private readonly AutoResetEvent frameSignal = new AutoResetEvent(false);
//    private readonly object decodeLock = new object();
//    private byte[] decodedRgb;
//    private int decW, decH;
//    private bool decodedReady;
//    private Texture2D fixedTex;
//    private Material activeMaterial;
//    private int decodeFailures;

//    private void OnEnable()
//    {
//        try
//        {
//            udp = new UdpClient(listenPort);
//            udp.Client.ReceiveBufferSize = 8 * 1024 * 1024;
//            running = true;
//            thread = new Thread(ReceiveLoop) { IsBackground = true };
//            thread.Start();
//            if (logStatus) Debug.Log("PassthroughFrameReceiver listening on UDP " + listenPort);

//            StbImage.stbi_set_flip_vertically_on_load(1);   // Unity textures are bottom-up
//            decodeThread = new Thread(DecodeLoop) { IsBackground = true };
//            decodeThread.Start();
//        }
//        catch (Exception e)
//        {
//            running = false;
//            Debug.LogError("PassthroughFrameReceiver could not bind port " + listenPort + ": " + e.Message);
//        }
//    }

//    private void OnDisable()
//    {
//        running = false;
//        if (udp != null) { udp.Close(); udp = null; }
//        thread = null;
//        frameSignal.Set();
//    }

//    private void OnDestroy()
//    {
//        if (texture != null) Destroy(texture);
//        frameSignal.Set();
//    }

//    private void Update()
//    {
//        byte[] rgb; int w, h;
//        lock (decodeLock)
//        {
//            if (!decodedReady || targetRenderer == null) return;
//            rgb = decodedRgb; w = decW; h = decH;
//            decodedReady = false;
//        }

//        if (fixedTex == null || fixedTex.width != w || fixedTex.height != h)
//        {
//            if (fixedTex != null) Destroy(fixedTex);
//            fixedTex = new Texture2D(w, h, TextureFormat.RGB24, false);
//            fixedTex.wrapMode = TextureWrapMode.Clamp;
//            fixedTex.filterMode = FilterMode.Bilinear;
//            if (activeMaterial != null) activeMaterial.mainTexture = fixedTex;
//        }

//        fixedTex.LoadRawTextureData(rgb);
//        fixedTex.Apply(false);

//        if (!materialConfigured)
//        {
//            if (stereo && stereoMaterial != null)
//            {
//                activeMaterial = new Material(stereoMaterial);
//                targetRenderer.material = activeMaterial;
//                activeMaterial.SetFloat("_FlipY", flipVertical ? 1f : 0f);
//            }
//            else
//            {
//                activeMaterial = targetRenderer.material;
//                activeMaterial.mainTextureScale = new Vector2(1f, flipVertical ? -1f : 1f);
//                activeMaterial.mainTextureOffset = new Vector2(0f, flipVertical ? 1f : 0f);
//            }
//            activeMaterial.mainTexture = fixedTex;
//            materialConfigured = true;
//        }

//        framesShown++;
//        if (logStatus && Time.unscaledTime >= nextLogTime)
//        {
//            nextLogTime = Time.unscaledTime + 3f;
//            Debug.Log("PassthroughFrameReceiver shown=" + framesShown + ", failed=" + decodeFailures +
//                      ", size=" + w + "x" + h);
//        }
//    }

//    //private void Update()
//    //{
//    //    // 1. Show the frame decoded last Update (it has had a full frame to upload)
//    //    if (pending != null && materialConfigured)
//    //    {
//    //        activeMaterial.mainTexture = pending;
//    //        texture = pending;
//    //        pending = null;
//    //    }

//    //    byte[] jpg = null;
//    //    lock (frameLock) { jpg = latestJpeg; latestJpeg = null; }
//    //    if (jpg == null || targetRenderer == null) return;

//    //    // 2. Reject broken JPEGs
//    //    if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8 ||
//    //        jpg[jpg.Length - 2] != 0xFF || jpg[jpg.Length - 1] != 0xD9)
//    //    { decodeFailures++; return; }

//    //    // 3. Decode into a texture that is neither shown nor pending
//    //    if (ring[ringWrite] == null) ring[ringWrite] = NewTex();
//    //    Texture2D dst = ring[ringWrite];
//    //    if (!dst.LoadImage(jpg, false) || dst.width < 16 || dst.height < 16)
//    //    { decodeFailures++; return; }

//    //    // 4. Reject blank frames, keep showing the previous good one
//    //    if (LooksBlank(dst))
//    //    {
//    //        blankFrames++;
//    //        // System.IO.File.WriteAllBytes(Application.persistentDataPath + "/blank_" + blankFrames + ".jpg", jpg);
//    //        return;
//    //    }

//    //    // 5. First frame: configure the material and show immediately
//    //    if (!materialConfigured)
//    //    {
//    //        if (stereo && stereoMaterial != null)
//    //        {
//    //            activeMaterial = new Material(stereoMaterial);
//    //            targetRenderer.material = activeMaterial;
//    //            activeMaterial.SetFloat("_FlipY", flipVertical ? 1f : 0f);
//    //        }
//    //        else
//    //        {
//    //            activeMaterial = targetRenderer.material;
//    //            activeMaterial.mainTextureScale = new Vector2(1f, flipVertical ? -1f : 1f);
//    //            activeMaterial.mainTextureOffset = new Vector2(0f, flipVertical ? 1f : 0f);
//    //        }
//    //        activeMaterial.mainTexture = dst;
//    //        texture = dst;
//    //        materialConfigured = true;
//    //    }
//    //    else
//    //    {
//    //        pending = dst;
//    //    }

//    //    ringWrite = (ringWrite + 1) % ring.Length;
//    //    framesShown++;

//    //    if (logStatus && Time.unscaledTime >= nextLogTime)
//    //    {
//    //        nextLogTime = Time.unscaledTime + 3f;
//    //        Debug.Log("PassthroughFrameReceiver shown=" + framesShown + ", failed=" + decodeFailures +
//    //                  ", blank=" + blankFrames + ", size=" + dst.width + "x" + dst.height);
//    //    }
//    //}

//    //update before white frames test
//    //private void Update()
//    //{
//    //    byte[] jpg = null;
//    //    lock (frameLock) { jpg = latestJpeg; latestJpeg = null; }
//    //    if (jpg == null || targetRenderer == null) return;

//    //    if (texture == null)
//    //    {
//    //        texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
//    //        texture.wrapMode = TextureWrapMode.Clamp;
//    //        texture.filterMode = FilterMode.Bilinear;
//    //    }

//    //    if (!texture.LoadImage(jpg, false)) return;

//    //    if (!materialConfigured)
//    //    {
//    //        if (stereo && stereoMaterial != null)
//    //        {
//    //            Material m = new Material(stereoMaterial);
//    //            targetRenderer.material = m;
//    //            m.mainTexture = texture;
//    //            m.SetFloat("_FlipY", flipVertical ? 1f : 0f);
//    //        }
//    //        else
//    //        {
//    //            Material m = targetRenderer.material;
//    //            m.mainTexture = texture;
//    //            m.mainTextureScale = new Vector2(1f, flipVertical ? -1f : 1f);
//    //            m.mainTextureOffset = new Vector2(0f, flipVertical ? 1f : 0f);
//    //        }
//    //        materialConfigured = true;
//    //    }

//    //    framesShown++;
//    //    if (logStatus && Time.unscaledTime >= nextLogTime)
//    //    {
//    //        nextLogTime = Time.unscaledTime + 3f;
//    //        Debug.Log("PassthroughFrameReceiver shown frames=" + framesShown + ", size=" + texture.width + "x" + texture.height);
//    //    }
//    //}

//    private void DecodeLoop()
//    {
//        while (running)
//        {
//            frameSignal.WaitOne(100);
//            byte[] jpg;
//            lock (frameLock) { jpg = latestJpeg; latestJpeg = null; }
//            if (jpg == null) continue;

//            try
//            {
//                ImageResult img = ImageResult.FromMemory(jpg, ColorComponents.RedGreenBlue);
//                lock (decodeLock)
//                {
//                    decodedRgb = img.Data;
//                    decW = img.Width;
//                    decH = img.Height;
//                    decodedReady = true;
//                }
//            }
//            catch { decodeFailures++; }
//        }
//    }

//    private Texture2D NewTex()
//    {
//        var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
//        t.wrapMode = TextureWrapMode.Clamp;
//        t.filterMode = FilterMode.Bilinear;
//        t.anisoLevel = 0;
//        return t;
//    }

//    // Blank = bright and almost no variation across a grid of samples
//    private static bool HalfIsBlank(Texture2D t, float x0, float x1)
//    {
//        const int n = 8;
//        float min = 1f, max = 0f;
//        for (int yi = 0; yi < n; yi++)
//            for (int xi = 0; xi < n; xi++)
//            {
//                int px = (int)(Mathf.Lerp(x0, x1, (xi + 0.5f) / n) * (t.width - 1));
//                int py = (int)(((yi + 0.5f) / n) * (t.height - 1));
//                Color c = t.GetPixel(px, py);
//                float l = (c.r + c.g + c.b) / 3f;
//                if (l < min) min = l;
//                if (l > max) max = l;
//            }
//        return min > 0.85f && (max - min) < 0.05f;
//    }

//    private bool LooksBlank(Texture2D t)
//    {
//        if (!stereo) return HalfIsBlank(t, 0f, 1f);
//        return HalfIsBlank(t, 0f, 0.5f) || HalfIsBlank(t, 0.5f, 1f);
//    }

//    //private void Update()
//    //{
//    //    byte[] jpg = null;
//    //    lock (frameLock) { jpg = latestJpeg; latestJpeg = null; }
//    //    if (jpg == null || targetRenderer == null) return;

//    //    // reject obviously broken JPEGs (must start FFD8 and end FFD9)
//    //    if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8 ||
//    //        jpg[jpg.Length - 2] != 0xFF || jpg[jpg.Length - 1] != 0xD9)
//    //    {
//    //        decodeFailures++;
//    //        return;
//    //    }

//    //    if (texture == null) texture = NewTex();
//    //    if (scratch == null) scratch = NewTex();

//    //    // decode off-screen, only swap on success
//    //    if (!scratch.LoadImage(jpg, false) || scratch.width < 16 || scratch.height < 16)
//    //    {
//    //        decodeFailures++;
//    //        return;
//    //    }
//    //    Texture2D tmp = texture; texture = scratch; scratch = tmp;

//    //    if (!materialConfigured)
//    //    {
//    //        if (stereo && stereoMaterial != null)
//    //        {
//    //            activeMaterial = new Material(stereoMaterial);
//    //            targetRenderer.material = activeMaterial;
//    //            activeMaterial.SetFloat("_FlipY", flipVertical ? 1f : 0f);
//    //        }
//    //        else
//    //        {
//    //            activeMaterial = targetRenderer.material;
//    //            activeMaterial.mainTextureScale = new Vector2(1f, flipVertical ? -1f : 1f);
//    //            activeMaterial.mainTextureOffset = new Vector2(0f, flipVertical ? 1f : 0f);
//    //        }
//    //        materialConfigured = true;
//    //    }
//    //    activeMaterial.mainTexture = texture;

//    //    framesShown++;
//    //    if (logStatus && Time.unscaledTime >= nextLogTime)
//    //    {
//    //        nextLogTime = Time.unscaledTime + 3f;
//    //        Debug.Log("PassthroughFrameReceiver shown=" + framesShown + ", failed=" + decodeFailures +
//    //                  ", size=" + texture.width + "x" + texture.height);
//    //    }
//    //}

//    private void ReceiveLoop()
//    {
//        IPEndPoint any = new IPEndPoint(IPAddress.Any, 0);
//        while (running)
//        {
//            try
//            {
//                byte[] data = udp.Receive(ref any);
//                HandlePacket(data);
//            }
//            catch (SocketException) { }
//            catch (ObjectDisposedException) { break; }
//            catch (Exception e) { Debug.LogWarning("PassthroughFrameReceiver: " + e.Message); }
//        }
//    }

//    private void HandlePacket(byte[] data)
//    {
//        if (data == null || data.Length <= 10 || data[0] != (byte)'P' || data[1] != (byte)'C') return;

//        uint frameId = (uint)(data[2] | (data[3] << 8) | (data[4] << 16) | (data[5] << 24));
//        int index = data[6] | (data[7] << 8);
//        int count = data[8] | (data[9] << 8);
//        if (count <= 0 || count > 512 || index >= count) return;

//        if (!hasFrame || frameId != currentFrame)
//        {
//            if (hasFrame && (int)(frameId - currentFrame) < 0) return;  // older frame, ignore
//            currentFrame = frameId;
//            hasFrame = true;
//            parts = new byte[count][];
//            expected = count;
//            received = 0;
//        }

//        if (parts == null || count != expected || parts[index] != null) return;

//        byte[] payload = new byte[data.Length - 10];
//        Buffer.BlockCopy(data, 10, payload, 0, payload.Length);
//        parts[index] = payload;
//        received++;

//        if (received < expected) return;

//        int total = 0;
//        for (int i = 0; i < expected; i++) total += parts[i].Length;
//        byte[] jpg = new byte[total];
//        int pos = 0;
//        for (int i = 0; i < expected; i++)
//        {
//            Buffer.BlockCopy(parts[i], 0, jpg, pos, parts[i].Length);
//            pos += parts[i].Length;
//        }

//        parts = null;   // later duplicates of this frame are ignored
//        lock (frameLock) { latestJpeg = jpg; }
//    }

//    public bool TryGetDisparityPx(float u, float v, out float disparity)
//    {
//        disparity = 0f;
//        byte[] rgb; int w, h;
//        lock (decodeLock) { rgb = decodedRgb; w = decW; h = decH; }
//        if (rgb == null) return false;

//        int hw = w / 2;
//        if (flipVertical) v = 1f - v;
//        int cx = Mathf.RoundToInt(u * (hw - 1));
//        int cy = Mathf.RoundToInt(v * (h - 1));
//        const int R = 8, maxD = 120;          // patch radius, max search in px
//        if (cx < R || cx >= hw - R || cy < R || cy >= h - R) return false;

//        float best = float.MaxValue, sum = 0; int n = 0, bestD = -1;
//        for (int d = 0; d <= maxD && cx - d - R >= 0; d++)
//        {
//            float sad = 0;
//            for (int dy = -R; dy <= R; dy += 2)
//                for (int dx = -R; dx <= R; dx += 2)
//                {
//                    int il = ((cy + dy) * w + (cx + dx)) * 3;
//                    int ir = ((cy + dy) * w + hw + (cx - d + dx)) * 3;
//                    sad += Mathf.Abs(rgb[il] - rgb[ir]) + Mathf.Abs(rgb[il + 1] - rgb[ir + 1]) + Mathf.Abs(rgb[il + 2] - rgb[ir + 2]);
//                }
//            sum += sad; n++;
//            if (sad < best) { best = sad; bestD = d; }
//        }
//        if (bestD < 1 || best > 0.6f * (sum / n)) return false;   // no clear match
//        disparity = bestD;
//        return true;
//    }

//}


using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using StbImageSharp;

[DisallowMultipleComponent]
public sealed class PassthroughFrameReceiver : MonoBehaviour
{
    public int listenPort = 5057;
    [Tooltip("The Quad_PV renderer under the billboard.")]
    public Renderer targetRenderer;
    [Tooltip("Flip the image vertically if it shows upside down.")]
    public bool flipVertical = false;
    public bool logStatus = true;
    public bool stereo = true;
    public Material stereoMaterial;

    [Header("Stereo block matching (used to find stroke depth)")]
    [Tooltip("Half size of the matching patch in pixels (of one eye image).")]
    public int matchPatchRadius = 8;
    public int minDisparityPx = 2;
    [Tooltip("Largest disparity searched, in pixels of one eye image.")]
    public int maxDisparityPx = 200;
    [Tooltip("Best match must be better than this fraction of the second best match (lower = stricter).")]
    public float matchUniquenessRatio = 0.85f;
    [Tooltip("Reject matches whose average per-channel difference is above this (0-255).")]
    public float matchMaxAvgDiff = 30f;
    [Tooltip("Reject flat patches (blank walls, gloves) with less contrast than this.")]
    public float matchMinPatchContrast = 6f;
    [Tooltip("Enable if nearby objects appear further RIGHT in the right image (depth comes out inverted).")]
    public bool invertDisparitySearch = false;

    [Tooltip("Max disparity difference (px) for left- and right-anchored matches to count as agreeing.")]
    public float eyeAgreementPx = 2.5f;
    [Tooltip("If the two eyes disagree and this is on, reject the point instead of picking the better eye.")]
    public bool rejectOnEyeDisagreement = false;

    private UdpClient udp;
    private Thread thread;
    private volatile bool running;
    private readonly object frameLock = new object();
    private byte[] latestJpeg;
    private int framesShown;
    private float nextLogTime;

    // reassembly state (receive thread only)
    private uint currentFrame;
    private bool hasFrame;
    private byte[][] parts;
    private int expected;
    private int received;

    private Thread decodeThread;
    private readonly AutoResetEvent frameSignal = new AutoResetEvent(false);
    private readonly object decodeLock = new object();
    private byte[] decodedRgb;
    private int decW, decH;
    private bool decodedReady;
    private Texture2D fixedTex;
    private Material activeMaterial;
    private bool materialConfigured;
    private int decodeFailures;
    private float pendingIpd = -1f;
    private float[] matchCosts;

    private void OnEnable()
    {
        try
        {
            udp = new UdpClient(listenPort);
            udp.Client.ReceiveBufferSize = 8 * 1024 * 1024;
            running = true;
            thread = new Thread(ReceiveLoop) { IsBackground = true };
            thread.Start();
            if (logStatus) Debug.Log("PassthroughFrameReceiver listening on UDP " + listenPort);

            StbImage.stbi_set_flip_vertically_on_load(1);   // Unity textures are bottom-up
            decodeThread = new Thread(DecodeLoop) { IsBackground = true };
            decodeThread.Start();
        }
        catch (Exception e)
        {
            running = false;
            Debug.LogError("PassthroughFrameReceiver could not bind port " + listenPort + ": " + e.Message);
        }
    }

    private void OnDisable()
    {
        running = false;
        if (udp != null) { udp.Close(); udp = null; }
        thread = null;
        frameSignal.Set();
    }

    private void OnDestroy()
    {
        if (fixedTex != null) Destroy(fixedTex);
        frameSignal.Set();
    }

    /// <summary>Sets the IPD used by the stereo shader to cancel the quad's own parallax.
    /// Should be the wearer's real IPD. Called by RemoteView.</summary>
    public void SetIpd(float ipdMeters)
    {
        pendingIpd = ipdMeters;
        ApplyIpd();
    }

    private void ApplyIpd()
    {
        if (activeMaterial != null && stereo && stereoMaterial != null && pendingIpd > 0f)
        {
            activeMaterial.SetFloat("_Ipd", pendingIpd);
        }
    }

    private void Update()
    {
        byte[] rgb; int w, h;
        lock (decodeLock)
        {
            if (!decodedReady || targetRenderer == null) return;
            rgb = decodedRgb; w = decW; h = decH;
            decodedReady = false;
        }

        if (fixedTex == null || fixedTex.width != w || fixedTex.height != h)
        {
            if (fixedTex != null) Destroy(fixedTex);
            fixedTex = new Texture2D(w, h, TextureFormat.RGB24, false);
            fixedTex.wrapMode = TextureWrapMode.Clamp;
            fixedTex.filterMode = FilterMode.Bilinear;
            if (activeMaterial != null) activeMaterial.mainTexture = fixedTex;
        }

        fixedTex.LoadRawTextureData(rgb);
        fixedTex.Apply(false);

        if (!materialConfigured)
        {
            if (stereo && stereoMaterial != null)
            {
                activeMaterial = new Material(stereoMaterial);
                targetRenderer.material = activeMaterial;
                activeMaterial.SetFloat("_FlipY", flipVertical ? 1f : 0f);
            }
            else
            {
                activeMaterial = targetRenderer.material;
                activeMaterial.mainTextureScale = new Vector2(1f, flipVertical ? -1f : 1f);
                activeMaterial.mainTextureOffset = new Vector2(0f, flipVertical ? 1f : 0f);
            }
            activeMaterial.mainTexture = fixedTex;
            materialConfigured = true;
            ApplyIpd();
        }

        framesShown++;
        if (logStatus && Time.unscaledTime >= nextLogTime)
        {
            nextLogTime = Time.unscaledTime + 3f;
            Debug.Log("PassthroughFrameReceiver shown=" + framesShown + ", failed=" + decodeFailures +
                      ", size=" + w + "x" + h);
        }
    }

    /// <summary>
    /// Finds the stereo disparity (in pixels of ONE eye image) of the content seen at the cyclopean
    /// image position (u, vTex). u and vTex are texture coordinates of the displayed quad
    /// (vTex already includes the flipVertical flip, row 0 = bottom). Main thread only.
    /// Matching is centred on the cyclopean point: left patch at cx + d/2, right patch at cx - d/2.
    /// </summary>
    //public bool TryGetDisparityPx(float u, float vTex, out float disparityPx, out float halfWidthPx)
    //{
    //    disparityPx = 0f;
    //    halfWidthPx = 0f;
    //    if (!stereo) return false;

    //    byte[] rgb; int w, h;
    //    lock (decodeLock) { rgb = decodedRgb; w = decW; h = decH; }
    //    if (rgb == null || w < 64 || h < 32) return false;

    //    int hw = w / 2;
    //    halfWidthPx = hw;
    //    int R = Mathf.Max(2, matchPatchRadius);
    //    int cx = Mathf.RoundToInt(Mathf.Clamp01(u) * (hw - 1));
    //    int cy = Mathf.RoundToInt(Mathf.Clamp01(vTex) * (h - 1));
    //    if (cy < R || cy >= h - R) return false;

    //    int sign = invertDisparitySearch ? -1 : 1;
    //    int minD = Mathf.Max(0, minDisparityPx);
    //    int maxD = Mathf.Max(minD + 2, maxDisparityPx);
    //    if (matchCosts == null || matchCosts.Length < maxD + 1) matchCosts = new float[maxD + 1];

    //    // Patch contrast check on the left image around the cyclopean point
    //    if (cx < R || cx >= hw - R) return false;
    //    float sum = 0f, sum2 = 0f; int n = 0;
    //    for (int dy = -R; dy <= R; dy += 2)
    //        for (int dx = -R; dx <= R; dx += 2)
    //        {
    //            int i = ((cy + dy) * w + (cx + dx)) * 3;
    //            float g = (rgb[i] + rgb[i + 1] + rgb[i + 2]) / 3f;
    //            sum += g; sum2 += g * g; n++;
    //        }
    //    float mean = sum / n;
    //    float contrast = Mathf.Sqrt(Mathf.Max(0f, sum2 / n - mean * mean));
    //    if (contrast < matchMinPatchContrast) return false;

    //    int bestD = -1;
    //    float best = float.MaxValue;
    //    for (int d = 0; d <= maxD; d++)
    //    {
    //        matchCosts[d] = float.MaxValue;
    //        if (d < minD) continue;

    //        int xl = cx + sign * (d / 2);
    //        int xr = xl - sign * d;
    //        if (xl < R || xl >= hw - R || xr < R || xr >= hw - R) continue;

    //        float sad = 0f;
    //        for (int dy = -R; dy <= R; dy += 2)
    //        {
    //            int rowBase = (cy + dy) * w;
    //            for (int dx = -R; dx <= R; dx += 2)
    //            {
    //                int il = (rowBase + xl + dx) * 3;
    //                int ir = (rowBase + hw + xr + dx) * 3;
    //                sad += Mathf.Abs(rgb[il] - rgb[ir])
    //                     + Mathf.Abs(rgb[il + 1] - rgb[ir + 1])
    //                     + Mathf.Abs(rgb[il + 2] - rgb[ir + 2]);
    //            }
    //        }

    //        matchCosts[d] = sad;
    //        if (sad < best) { best = sad; bestD = d; }
    //    }

    //    if (bestD < 1) return false;
    //    if (best / (n * 3f) > matchMaxAvgDiff) return false;

    //    // Uniqueness: best must clearly beat the best candidate that is not a neighbour of it
    //    float second = float.MaxValue;
    //    for (int d = minD; d <= maxD; d++)
    //    {
    //        if (Mathf.Abs(d - bestD) <= 2) continue;
    //        if (matchCosts[d] < second) second = matchCosts[d];
    //    }
    //    if (second < float.MaxValue && best > matchUniquenessRatio * second) return false;

    //    // Sub-pixel refinement (parabola through the three costs around the minimum)
    //    float refined = bestD;
    //    if (bestD - 1 >= minD && bestD + 1 <= maxD &&
    //        matchCosts[bestD - 1] < float.MaxValue && matchCosts[bestD + 1] < float.MaxValue)
    //    {
    //        float c0 = matchCosts[bestD - 1], c1 = matchCosts[bestD], c2 = matchCosts[bestD + 1];
    //        float denom = c0 - 2f * c1 + c2;
    //        if (denom > 1e-4f)
    //        {
    //            refined += Mathf.Clamp(0.5f * (c0 - c2) / denom, -0.5f, 0.5f);
    //        }
    //    }

    //    if (refined < 1f) return false;
    //    disparityPx = refined;
    //    return true;
    //}

    public bool TryGetDisparityPx(float u, float vTex, out float disparityPx, out float halfWidthPx)
    {
        disparityPx = 0f;
        halfWidthPx = 0f;
        if (!stereo) return false;

        byte[] rgb; int w, h;
        lock (decodeLock) { rgb = decodedRgb; w = decW; h = decH; }
        if (rgb == null || w < 64 || h < 32) return false;

        int hw = w / 2;
        halfWidthPx = hw;
        int R = Mathf.Max(2, matchPatchRadius);
        int cx = Mathf.RoundToInt(Mathf.Clamp01(u) * (hw - 1));
        int cy = Mathf.RoundToInt(Mathf.Clamp01(vTex) * (h - 1));
        if (cy < R || cy >= h - R) return false;
        if (cx < R || cx >= hw - R) return false;

        int sign = invertDisparitySearch ? -1 : 1;
        int minD = Mathf.Max(0, minDisparityPx);
        int maxD = Mathf.Max(minD + 2, maxDisparityPx);
        if (matchCosts == null || matchCosts.Length < maxD + 1) matchCosts = new float[maxD + 1];

        // Patch contrast check (left image)
        float sum = 0f, sum2 = 0f; int n = 0;
        for (int dy = -R; dy <= R; dy += 2)
            for (int dx = -R; dx <= R; dx += 2)
            {
                int i = ((cy + dy) * w + (cx + dx)) * 3;
                float g = (rgb[i] + rgb[i + 1] + rgb[i + 2]) / 3f;
                sum += g; sum2 += g * g; n++;
            }
        float mean = sum / n;
        float contrast = Mathf.Sqrt(Mathf.Max(0f, sum2 / n - mean * mean));
        if (contrast < matchMinPatchContrast) return false;

        // Match once anchored on the left eye, once anchored on the right eye
        float dL, dR, ratioL, ratioR;
        bool okL = MatchAnchored(rgb, w, hw, cx, cy, R, true, minD, maxD, sign, n, out dL, out ratioL);
        bool okR = MatchAnchored(rgb, w, hw, cx, cy, R, false, minD, maxD, sign, n, out dR, out ratioR);

        if (!okL && !okR) return false;

        if (okL && okR)
        {
            float tol = Mathf.Max(eyeAgreementPx, 0.1f * 0.5f * (dL + dR));
            if (Mathf.Abs(dL - dR) <= tol)
            {
                disparityPx = 0.5f * (dL + dR);          // both agree
            }
            else
            {
                if (rejectOnEyeDisagreement) return false;
                disparityPx = ratioL <= ratioR ? dL : dR; // pick the eye with the clearer match
            }
        }
        else
        {
            disparityPx = okL ? dL : dR;                  // only one eye has usable data
        }

        return disparityPx >= 1f;
    }

    private bool MatchAnchored(byte[] rgb, int w, int hw, int cx, int cy, int R, bool anchorLeft,
                               int minD, int maxD, int sign, int sampleCount,
                               out float disparity, out float ratio)
    {
        disparity = 0f;
        ratio = float.MaxValue;

        int bestD = -1;
        float best = float.MaxValue;

        for (int d = 0; d <= maxD; d++)
        {
            matchCosts[d] = float.MaxValue;
            if (d < minD) continue;

            int xl, xr;
            if (anchorLeft) { xl = cx; xr = cx - sign * d; }
            else { xr = cx; xl = cx + sign * d; }
            if (xl < R || xl >= hw - R || xr < R || xr >= hw - R) continue;

            float sad = 0f;
            for (int dy = -R; dy <= R; dy += 2)
            {
                int rowBase = (cy + dy) * w;
                for (int dx = -R; dx <= R; dx += 2)
                {
                    int il = (rowBase + xl + dx) * 3;
                    int ir = (rowBase + hw + xr + dx) * 3;
                    sad += Mathf.Abs(rgb[il] - rgb[ir])
                         + Mathf.Abs(rgb[il + 1] - rgb[ir + 1])
                         + Mathf.Abs(rgb[il + 2] - rgb[ir + 2]);
                }
            }

            matchCosts[d] = sad;
            if (sad < best) { best = sad; bestD = d; }
        }

        if (bestD < 1) return false;
        if (best / (sampleCount * 3f) > matchMaxAvgDiff) return false;

        float second = float.MaxValue;
        for (int d = minD; d <= maxD; d++)
        {
            if (Mathf.Abs(d - bestD) <= 2) continue;
            if (matchCosts[d] < second) second = matchCosts[d];
        }

        ratio = (second < float.MaxValue && second > 1e-3f) ? best / second : 0.5f;
        if (ratio > matchUniquenessRatio) return false;

        float refined = bestD;
        if (bestD - 1 >= minD && bestD + 1 <= maxD &&
            matchCosts[bestD - 1] < float.MaxValue && matchCosts[bestD + 1] < float.MaxValue)
        {
            float c0 = matchCosts[bestD - 1], c1 = matchCosts[bestD], c2 = matchCosts[bestD + 1];
            float denom = c0 - 2f * c1 + c2;
            if (denom > 1e-4f)
                refined += Mathf.Clamp(0.5f * (c0 - c2) / denom, -0.5f, 0.5f);
        }

        if (refined < 1f) return false;
        disparity = refined;
        return true;
    }



    private void DecodeLoop()
    {
        while (running)
        {
            frameSignal.WaitOne(100);
            byte[] jpg;
            lock (frameLock) { jpg = latestJpeg; latestJpeg = null; }
            if (jpg == null) continue;

            try
            {
                ImageResult img = ImageResult.FromMemory(jpg, ColorComponents.RedGreenBlue);
                lock (decodeLock)
                {
                    decodedRgb = img.Data;
                    decW = img.Width;
                    decH = img.Height;
                    decodedReady = true;
                }
            }
            catch { decodeFailures++; }
        }
    }

    private void ReceiveLoop()
    {
        IPEndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = udp.Receive(ref any);
                HandlePacket(data);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { break; }
            catch (Exception e) { Debug.LogWarning("PassthroughFrameReceiver: " + e.Message); }
        }
    }

    private void HandlePacket(byte[] data)
    {
        if (data == null || data.Length <= 10 || data[0] != (byte)'P' || data[1] != (byte)'C') return;

        uint frameId = (uint)(data[2] | (data[3] << 8) | (data[4] << 16) | (data[5] << 24));
        int index = data[6] | (data[7] << 8);
        int count = data[8] | (data[9] << 8);
        if (count <= 0 || count > 512 || index >= count) return;

        if (!hasFrame || frameId != currentFrame)
        {
            if (hasFrame && (int)(frameId - currentFrame) < 0) return;  // older frame, ignore
            currentFrame = frameId;
            hasFrame = true;
            parts = new byte[count][];
            expected = count;
            received = 0;
        }

        if (parts == null || count != expected || parts[index] != null) return;

        byte[] payload = new byte[data.Length - 10];
        Buffer.BlockCopy(data, 10, payload, 0, payload.Length);
        parts[index] = payload;
        received++;

        if (received < expected) return;

        int total = 0;
        for (int i = 0; i < expected; i++) total += parts[i].Length;
        byte[] jpg = new byte[total];
        int pos = 0;
        for (int i = 0; i < expected; i++)
        {
            Buffer.BlockCopy(parts[i], 0, jpg, pos, parts[i].Length);
            pos += parts[i].Length;
        }

        parts = null;   // later duplicates of this frame are ignored
        lock (frameLock) { latestJpeg = jpg; }
        frameSignal.Set();
    }
}
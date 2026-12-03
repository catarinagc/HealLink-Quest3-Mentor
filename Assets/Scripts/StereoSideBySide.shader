Shader "Custom/StereoSideBySide"
{
    Properties
    {
        _MainTex ("Side-by-side texture (L|R)", 2D) = "red" {}
        _FlipY ("Flip Y (0/1)", Float) = 0
        _Ipd ("Receiver IPD (m)", Float) = 0.063
        _EdgeFeather ("Edge feather width (fraction of quad)", Range(0, 0.5)) = 0.08
        _EdgeBlur ("Edge blur radius (fraction of quad)", Range(0, 0.1)) = 0.03
        _EdgeAlpha ("Fade edge to transparent (0/1)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 aux : TEXCOORD1;      // xy = quad uv (0..1), z = eye index
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float _FlipY;
            float _Ipd;
            float _EdgeFeather;
            float _EdgeBlur;
            float _EdgeAlpha;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float eye = unity_StereoEyeIndex > 0.5 ? 1.0 : 0.0;

                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 camRight = normalize(UNITY_MATRIX_V[0].xyz);
                wp += camRight * (eye - 0.5) * _Ipd;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));

                o.aux = float3(v.uv, eye);   // original uv, before flip and eye mapping

                float2 uv = v.uv;
                if (_FlipY > 0.5) uv.y = 1.0 - uv.y;
                uv.x = clamp(uv.x, 0.002, 0.998) * 0.5 + eye * 0.5;
                o.uv = uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 q = i.aux.xy;
                float eye = i.aux.z;

                // 0 at the quad edge, 1 once we are _EdgeFeather inside it
                float d = min(min(q.x, 1.0 - q.x), min(q.y, 1.0 - q.y));
                float t = saturate(d / max(_EdgeFeather, 1e-4));
                t = t * t * (3.0 - 2.0 * t);                      // smoothstep

                float3 col;
                if (t > 0.999 || _EdgeBlur <= 0.0)
                {
                    col = tex2Dlod(_MainTex, float4(i.uv, 0, 0)).rgb;
                }
                else
                {
                    // blur grows towards the edge; offsets are in texture uv
                    float r = (1.0 - t) * _EdgeBlur;
                    float2 off = float2(r * 0.5, r);              // u only spans half the texture
                    float lo = eye * 0.5 + 0.001;
                    float hi = eye * 0.5 + 0.499;                 // stay inside this eye's half

                    float3 sum = 0;
                    [unroll] for (int dx = -1; dx <= 1; dx++)
                    {
                        [unroll] for (int dy = -1; dy <= 1; dy++)
                        {
                            float2 uv = i.uv + float2(dx * off.x, dy * off.y);
                            uv.x = clamp(uv.x, lo, hi);
                            uv.y = saturate(uv.y);
                            sum += tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb;
                        }
                    }
                    col = sum / 9.0;
                }

                float a = (_EdgeAlpha > 0.5) ? t : 1.0;
                return fixed4(col, a);
            }
            ENDCG
        }
    }
}
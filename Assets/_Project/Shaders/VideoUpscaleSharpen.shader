Shader "CardboardXR/VideoUpscaleSharpen"
{
    Properties
    {
        _MainTex ("Video Texture", 2D) = "white" {}
        _Sharpness ("Sharpness", Range(0.0, 1.0)) = 0.65
        _EdgeBoost ("Edge Contrast Boost", Range(0.0, 0.5)) = 0.15
        _Denoise ("Mild Anti-Block Denoise", Range(0.0, 1.0)) = 0.10
        [Toggle] _InvertCull ("Inside-Out (360 Sphere)", Float) = 1
        _CullMode ("Cull Mode (0=Off, 1=Front, 2=Back)", Float) = 1
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "IgnoreProjector"="True" }
        LOD 100
        Cull [_CullMode]
        ZWrite On
        Lighting Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Sharpness;
            float _EdgeBoost;
            float _Denoise;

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float Luma(float3 c)
            {
                return dot(c, float3(0.299, 0.587, 0.114));
            }

            // Lightweight 5-tap RCAS-inspired Contrast Adaptive Sharpening + mild anti-ringing clamp.
            // Designed for 1080p -> sharper VR headset presentation on iPhone 12 Pro Metal GPU at low heat.
            fixed4 frag(v2f i) : SV_Target
            {
                float2 t = _MainTex_TexelSize.xy;
                float3 c = tex2D(_MainTex, i.uv).rgb;
                if (_Sharpness <= 0.001 && _EdgeBoost <= 0.001)
                    return fixed4(c, 1.0);

                float3 n = tex2D(_MainTex, i.uv + float2(0.0,  t.y)).rgb;
                float3 s = tex2D(_MainTex, i.uv + float2(0.0, -t.y)).rgb;
                float3 e = tex2D(_MainTex, i.uv + float2( t.x, 0.0)).rgb;
                float3 w = tex2D(_MainTex, i.uv + float2(-t.x, 0.0)).rgb;

                // Soft neighbor average for gentle compression-block suppression on low-bitrate 1080p streams.
                float3 avg = (n + s + e + w) * 0.25;
                float lC = Luma(c);
                float lAvg = Luma(avg);
                float diffLuma = abs(lC - lAvg);

                // Adaptive gate: smooth flat areas slightly (kills H.264 banding/blocks), sharpen real edges.
                float flatMask = 1.0 - smoothstep(0.015, 0.075, diffLuma);
                float3 baseCol = lerp(c, avg, flatMask * _Denoise * 0.35);

                // Local min/max clamp prevents bright/dark halos around high-contrast VR edges.
                float3 minCol = min(c, min(min(n, s), min(e, w)));
                float3 maxCol = max(c, max(max(n, s), max(e, w)));

                float3 highPass = baseCol - avg;
                float strength = _Sharpness * (0.45 + 0.90 * smoothstep(0.01, 0.14, diffLuma));
                strength += _EdgeBoost * smoothstep(0.04, 0.20, diffLuma);

                float3 sharpened = baseCol + highPass * strength;
                sharpened = clamp(sharpened, minCol, maxCol);
                return fixed4(saturate(sharpened), 1.0);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

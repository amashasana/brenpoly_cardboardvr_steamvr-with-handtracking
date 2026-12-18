Shader "CardboardXR/ProjectedEffectsOverlay"
{
    Properties
    {
        _SceneMode ("Scene Mode (0=None,1=Ocean,2=Rainforest,3=Sunset,4=CinemaHall,5=NightSky)", Float) = 0
        _EffectIntensity ("Effect Intensity", Range(0, 1)) = 0
        _ScreenLightPos ("Movie Screen Light Pos", Vector) = (0, 0.25, 2.8, 0)
        _ScreenLightColor ("Movie Screen Light Color", Color) = (0.95, 0.88, 0.78, 1)
        _ScreenLightIntensity ("Movie Screen Light Intensity", Range(0, 2)) = 0
        _Opacity ("Master Opacity", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "IgnoreProjector" = "True" }
        LOD 100
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _SceneMode;
            float _EffectIntensity;
            float4 _ScreenLightPos;
            fixed4 _ScreenLightColor;
            float _ScreenLightIntensity;
            float _Opacity;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.17);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(hash21(i), hash21(i + float2(1.0, 0.0)), f.x),
                    lerp(hash21(i + float2(0.0, 1.0)), hash21(i + float2(1.0, 1.0)), f.x),
                    f.y
                );
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float fx = saturate(_EffectIntensity) * saturate(_Opacity);
                if (fx < 0.01)
                    return fixed4(0, 0, 0, 0);

                float2 centered = (i.uv - 0.5) * 2.0;
                float r = length(centered);
                // Fade smoothly toward outer rim & right underneath viewer so edges are invisible.
                float edgeFade = smoothstep(1.0, 0.58, r) * smoothstep(0.04, 0.22, r);
                float t = _Time.y;
                float3 rgb = float3(0, 0, 0);
                float alpha = 0.0;

                if (_SceneMode > 1.5 && _SceneMode < 2.5)
                {
                    // Rainforest: soft drifting transparent ground fog hugging the forest floor.
                    float n1 = vnoise(centered * 3.8 + float2(t * 0.08, -t * 0.04));
                    float n2 = vnoise(centered * 7.2 + float2(-t * 0.05, t * 0.06));
                    float mist = smoothstep(0.32, 0.80, 0.6 * n1 + 0.4 * n2);
                    rgb = float3(0.70, 0.82, 0.78);
                    alpha = mist * edgeFade * 0.22 * fx;
                }
                else if (_SceneMode > 3.5 && _SceneMode < 4.5 && _ScreenLightIntensity > 0.01)
                {
                    // Cinema Hall: transparent live movie-screen bounce light pool across the floor.
                    float3 toLight = _ScreenLightPos.xyz - i.worldPos;
                    float distSq = dot(toLight, toLight) + 2.2;
                    float pool = saturate(6.5 / distSq);
                    rgb = _ScreenLightColor.rgb;
                    alpha = pool * edgeFade * _ScreenLightIntensity * 0.28 * fx;
                }
                else if (_SceneMode > 4.5 && _SceneMode < 5.5)
                {
                    // Night Sky: subtle cool nocturnal ground haze.
                    float n = vnoise(centered * 4.5 + float2(t * 0.04, t * 0.02));
                    rgb = float3(0.18, 0.26, 0.42);
                    alpha = smoothstep(0.38, 0.84, n) * edgeFade * 0.14 * fx;
                }

                return fixed4(saturate(rgb), saturate(alpha));
            }
            ENDCG
        }
    }
    FallBack Off
}

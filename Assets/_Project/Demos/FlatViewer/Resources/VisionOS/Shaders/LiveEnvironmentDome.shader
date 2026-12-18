Shader "CardboardXR/LiveEnvironmentDome"
{
    Properties
    {
        _BaseMap ("Panorama", 2D) = "white" {}
        _BaseColor ("Tint & Alpha", Color) = (1, 1, 1, 1)
        _SceneMode ("Scene Mode (0=None,1=Ocean,2=Rainforest,3=Sunset,4=FilmHall)", Float) = 0
        _EffectIntensity ("Effect Intensity", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Background+10" "IgnoreProjector" = "True" }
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

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            fixed4 _BaseColor;
            float _SceneMode;
            float _EffectIntensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float fbm(float2 p)
            {
                float v = 0.0;
                float amp = 0.5;
                v += amp * vnoise(p); p *= 2.03; amp *= 0.5;
                v += amp * vnoise(p); p *= 2.01; amp *= 0.5;
                v += amp * vnoise(p);
                return v;
            }

            // Periodic horizontal coordinates around u=[0,1] so clouds & mist never show a seam.
            float fbmWrap(float u, float v, float scaleX, float scaleY, float drift)
            {
                float angle = u * 6.2831853 + drift;
                float2 p = float2(cos(angle) * scaleX + 17.3, sin(angle) * scaleX + v * scaleY);
                return fbm(p);
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float t = _Time.y;
                float2 uv = i.uv;
                float fx = saturate(_EffectIntensity);

                // Periodic water-ripple UV distortion on the lower hemisphere in Ocean mode.
                if (_SceneMode > 0.5 && _SceneMode < 1.5 && fx > 0.01 && uv.y < 0.49)
                {
                    float waterMask = saturate((0.49 - uv.y) * 5.0);
                    float ang = uv.x * 6.2831853;
                    float wave1 = sin(ang * 12.0 + t * 1.9 + uv.y * 42.0);
                    float wave2 = sin(ang * 19.0 - t * 1.4 + uv.y * 66.0);
                    uv.x = frac(uv.x + (wave1 + wave2) * 0.0014 * waterMask * fx);
                    uv.y = clamp(uv.y + cos(ang * 10.0 + t * 1.6) * 0.0008 * waterMask * fx, 0.0, 1.0);
                }

                fixed4 col = tex2D(_BaseMap, uv);
                float3 rgb = col.rgb;

                if (fx > 0.01)
                {
                    if (_SceneMode > 0.5 && _SceneMode < 1.5)
                    {
                        // Ocean: seamless drifting clouds above horizon + shimmering water sparkles below.
                        if (uv.y > 0.48)
                        {
                            float skyMask = saturate((uv.y - 0.48) * 3.0) * saturate((0.96 - uv.y) * 4.0);
                            float c = fbmWrap(uv.x, uv.y, 1.8, 6.0, t * 0.05);
                            float cloudAlpha = smoothstep(0.50, 0.80, c) * skyMask * 0.24 * fx;
                            rgb = lerp(rgb, float3(0.95, 0.97, 1.0), cloudAlpha);
                        }
                        else
                        {
                            float wMask = saturate((0.48 - uv.y) * 4.5);
                            float ang = uv.x * 6.2831853;
                            float sp = vnoise(float2(cos(ang) * 14.0 + t * 0.55, sin(ang) * 14.0 + uv.y * 48.0 - t * 0.25));
                            float sparkle = smoothstep(0.76, 0.96, sp) * wMask * 0.26 * fx;
                            rgb += float3(0.85, 0.96, 1.0) * sparkle;
                        }
                    }
                    else if (_SceneMode > 1.5 && _SceneMode < 2.5)
                    {
                        // Rainforest: seamless drifting cool canopy mist bands (Metal-safe d*d, no pow).
                        float dm = (uv.y - 0.47) * 5.2;
                        float mistBand = exp(-(dm * dm));
                        float m1 = fbmWrap(uv.x, uv.y, 1.4, 4.0, t * 0.06);
                        float m2 = fbmWrap(uv.x, uv.y, 2.2, 5.0, -t * 0.04);
                        float mist = smoothstep(0.32, 0.78, 0.6 * m1 + 0.4 * m2) * mistBand * 0.34 * fx;
                        rgb = lerp(rgb, float3(0.68, 0.78, 0.74), mist);
                    }
                    else if (_SceneMode > 2.5 && _SceneMode < 3.5)
                    {
                        // Sunset: warm glowing high clouds + gentle golden horizon pulse (Metal-safe d*d).
                        float dh = (uv.y - 0.50) * 6.0;
                        float horizon = exp(-(dh * dh));
                        float pulse = 0.85 + 0.15 * sin(t * 0.45);
                        rgb += float3(1.0, 0.48, 0.16) * horizon * 0.14 * pulse * fx;
                        if (uv.y > 0.49)
                        {
                            float sMask = saturate((uv.y - 0.49) * 3.0);
                            float sc = fbmWrap(uv.x, uv.y, 1.5, 5.0, t * 0.035);
                            float cGlow = smoothstep(0.48, 0.80, sc) * sMask * 0.20 * fx;
                            rgb = lerp(rgb, float3(1.0, 0.68, 0.42), cGlow);
                        }
                    }
                    else if (_SceneMode > 3.5 && _SceneMode < 4.5)
                    {
                        // Film Hall: subtle warm theater projector breathing glow (Metal-safe d*d).
                        float db = (uv.x - 0.5) * 4.2;
                        float beam = exp(-(db * db)) * saturate(1.0 - abs(uv.y - 0.55) * 2.4);
                        float flicker = 0.90 + 0.10 * sin(t * 2.1) * sin(t * 0.7);
                        rgb += float3(1.0, 0.86, 0.66) * beam * 0.07 * flicker * fx;
                    }
                }

                rgb *= _BaseColor.rgb;
                return fixed4(saturate(rgb), _BaseColor.a);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

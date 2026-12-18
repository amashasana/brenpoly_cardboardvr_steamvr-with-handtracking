Shader "CardboardXR/LiveEnvironmentDome"
{
    Properties
    {
        _BaseMap ("Panorama", 2D) = "white" {}
        _BaseColor ("Tint & Alpha", Color) = (1, 1, 1, 1)
        _SceneMode ("Scene Mode (0=None,1=Ocean,2=Rainforest,3=Sunset,4=CinemaHall,5=NightSky)", Float) = 0
        _EffectIntensity ("Effect Intensity", Range(0, 1)) = 0
        _ScatDir ("HDRI Sun Light Direction", Vector) = (0.598, 0.496, 0.630, 0)
        _UseCrispLod ("Use Mip-Free Crisp 4K Sampling", Float) = 1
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
            float4 _ScatDir;
            float _UseCrispLod;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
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

            // Periodic 360-degree wrap along equirectangular u so there is zero vertical seam.
            float fbmWrap(float u, float v, float freqCircle, float freqV, float drift)
            {
                float ang = u * 6.2831853 + drift;
                return fbm(float2(cos(ang) * freqCircle + 3.1, sin(ang) * freqCircle + 1.7 + v * freqV));
            }

            // Smooth, wide Henyey-Greenstein Mie scattering anchored directly at the HDRI sun (zero pow/log).
            float mieScatter(float cosTheta, float g)
            {
                float g2 = g * g;
                float denom = max(0.10, 1.0 + g2 - 2.0 * g * cosTheta);
                float inv = 1.0 / denom;
                return (1.0 - g2) * inv * sqrt(inv) * 0.11;
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 vd = wp - _WorldSpaceCameraPos;
                o.viewDir = normalize(vd + float3(0.0, 0.0001, 0.0));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float t = _Time.y;
                float fx = saturate(_EffectIntensity);
                float3 dir = normalize(i.viewDir + float3(0.0, 0.0001, 0.0));
                float3 sunDir = normalize(_ScatDir.xyz + float3(0.0, 0.001, 0.0));
                float cosTheta = clamp(dot(dir, sunDir), -1.0, 1.0);

                // Subtle atmospheric horizon refraction ONLY for Sunset heat haze (Ocean stays crisp).
                if (_SceneMode > 2.5 && _SceneMode < 3.5 && fx > 0.01)
                {
                    float dhR = (uv.y - 0.50) * 14.0;
                    float refBand = exp(-(dhR * dhR));
                    float shim = sin(uv.x * 90.0 + t * 1.4) * cos(uv.y * 120.0 - t * 0.9);
                    uv.x = frac(uv.x + shim * 0.00038 * refBand * fx);
                    uv.y = clamp(uv.y + shim * 0.00028 * refBand * fx, 0.0, 1.0);
                }

                // Mip-free crisp 4K sampling eliminates Metal atan2/seam blur.
                fixed4 col = _UseCrispLod > 0.5
                    ? tex2Dlod(_BaseMap, float4(uv, 0.0, 0.0))
                    : tex2D(_BaseMap, uv);
                float3 rgb = col.rgb;

                if (fx > 0.01)
                {
                    float elev = dir.y;
                    float rayleighHorizon = exp(-(elev * 3.8) * (elev * 3.8));
                    // Silky-smooth continuous breathing sweep anchored on the HDRI sun direction.
                    float smoothSweep = 0.86 + 0.14 * sin(t * 0.35);

                    if (_SceneMode > 0.5 && _SceneMode < 1.5)
                    {
                        // Ocean: clean 4K photo + gentle drifting high clouds + HDRI sun glow.
                        if (uv.y > 0.48)
                        {
                            float skyMask = saturate((uv.y - 0.48) * 3.2) * saturate((0.97 - uv.y) * 4.0);
                            float c1 = fbmWrap(uv.x, uv.y, 1.7, 5.5, t * 0.032);
                            float c2 = fbmWrap(uv.x, uv.y, 3.0, 9.0, t * 0.020 + 1.2);
                            float cloudAlpha = smoothstep(0.52, 0.84, 0.65 * c1 + 0.35 * c2) * skyMask * 0.18 * fx;
                            rgb = lerp(rgb, float3(0.96, 0.98, 1.0), cloudAlpha);
                        }
                        float mie = mieScatter(cosTheta, 0.55) * saturate(0.35 + elev * 1.3) * smoothSweep * fx;
                        rgb += float3(1.0, 0.93, 0.80) * min(mie, 0.20);
                        rgb = lerp(rgb, float3(0.76, 0.86, 0.94), rayleighHorizon * 0.12 * fx);
                    }
                    else if (_SceneMode > 1.5 && _SceneMode < 2.5)
                    {
                        // Rainforest: smooth canopy mist + silky radial Mie sunlight fan from the real HDRI opening.
                        float dmLow = (uv.y - 0.45) * 5.6;
                        float dmMid = (uv.y - 0.54) * 4.2;
                        float fogLowBand = exp(-(dmLow * dmLow));
                        float fogMidBand = exp(-(dmMid * dmMid));
                        float fNear = fbmWrap(uv.x, uv.y, 1.3, 3.8, t * 0.042);
                        float fFar = fbmWrap(uv.x, uv.y, 2.4, 6.2, -t * 0.026 + 0.9);
                        float volDensity = saturate(
                            smoothstep(0.30, 0.80, fNear) * fogLowBand * 0.38
                            + smoothstep(0.38, 0.84, fFar) * fogMidBand * 0.24
                        ) * fx;

                        // Wide, smooth forward-scattered sunbeam halo aligned to actual HDRI canopy light.
                        float sunCone = smoothstep(0.15, 0.98, cosTheta);
                        float beamPulse = 0.82 + 0.18 * sin(t * 0.28 + cosTheta * 1.2);
                        float shafts = sunCone * sunCone * saturate((elev + 0.25) * 1.4) * 0.14 * beamPulse * fx;
                        float mie = mieScatter(cosTheta, 0.48) * smoothSweep * (0.45 + volDensity);

                        float3 fogCol = lerp(float3(0.58, 0.70, 0.67), float3(0.84, 0.93, 0.85), saturate(mie * 2.0));
                        rgb = lerp(rgb, fogCol, saturate(volDensity * 0.72));
                        rgb += float3(0.86, 0.95, 0.80) * (shafts + min(mie, 0.16));
                    }
                    else if (_SceneMode > 2.5 && _SceneMode < 3.5)
                    {
                        // Sunset: silky golden scattering centered on the actual HDRI low sun.
                        float mie = mieScatter(cosTheta, 0.62) * smoothSweep * saturate(0.65 - abs(elev) * 0.7) * fx;
                        rgb += float3(1.0, 0.54, 0.22) * (rayleighHorizon * 0.16 * smoothSweep * fx + min(mie, 0.28));
                        if (uv.y > 0.48)
                        {
                            float sMask = saturate((uv.y - 0.48) * 3.2);
                            float sc = fbmWrap(uv.x, uv.y, 1.5, 4.8, t * 0.026);
                            float cGlow = smoothstep(0.48, 0.82, sc) * sMask * 0.20 * fx;
                            rgb = lerp(rgb, float3(1.0, 0.68, 0.40), cGlow);
                        }
                    }
                    else if (_SceneMode > 3.5 && _SceneMode < 4.5)
                    {
                        // Cinema Hall: smooth gentle overhead/screen light cone anchored to HDRI ceiling light.
                        float hallGlow = smoothstep(0.20, 0.98, cosTheta) * (0.88 + 0.12 * sin(t * 0.45));
                        rgb += float3(1.0, 0.88, 0.70) * hallGlow * 0.09 * fx;
                    }
                    else if (_SceneMode > 4.5 && _SceneMode < 5.5)
                    {
                        // Night Sky: crisp subtle star twinkle + smooth cool indigo airglow aligned to Milky Way zenith.
                        float lum = dot(rgb, float3(0.299, 0.587, 0.114));
                        float starMask = smoothstep(0.44, 0.88, lum) * saturate((uv.y - 0.48) * 4.0);
                        float tw = vnoise(float2(floor(uv.x * 240.0) * 0.13 + t * 1.1, floor(uv.y * 120.0) * 0.17 - t * 0.9));
                        rgb += rgb * starMask * (tw - 0.35) * 0.48 * fx;
                        float mie = mieScatter(cosTheta, 0.50) * smoothSweep * saturate(0.35 + elev) * fx;
                        rgb += float3(0.46, 0.60, 0.92) * min(mie, 0.13);
                        float dn = (uv.y - 0.46) * 6.5;
                        float nMistBand = exp(-(dn * dn));
                        float nMist = smoothstep(0.40, 0.84, fbmWrap(uv.x, uv.y, 1.8, 5.0, t * 0.022)) * nMistBand * 0.16 * fx;
                        rgb = lerp(rgb, float3(0.18, 0.24, 0.36), nMist);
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

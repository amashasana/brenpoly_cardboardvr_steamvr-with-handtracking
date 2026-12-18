Shader "CardboardXR/LiveEnvironmentDome"
{
    Properties
    {
        _BaseMap ("Panorama", 2D) = "white" {}
        _BaseColor ("Tint & Alpha", Color) = (1, 1, 1, 1)
        _SceneMode ("Scene Mode (0=None,1=Ocean,2=Rainforest,3=Sunset,4=CinemaHall,5=NightSky)", Float) = 0
        _EffectIntensity ("Effect Intensity", Range(0, 1)) = 0
        _ScatDir ("Scattering Light Direction", Vector) = (0.0, 0.22, 0.97, 0)
        _SceneOrigin ("Projection Origin", Vector) = (0, 0, 0, 0)
        _UseProjection ("Use 3D Equirectangular Projection", Float) = 1
        _ScreenLightPos ("Movie Screen Light Pos", Vector) = (0, 0.2, 2.2, 0)
        _ScreenLightColor ("Movie Screen Light Color", Color) = (0.9, 0.85, 0.78, 0)
        _ScreenLightIntensity ("Movie Screen Light Intensity", Range(0, 2)) = 0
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
            float4 _SceneOrigin;
            float _UseProjection;
            float4 _ScreenLightPos;
            fixed4 _ScreenLightColor;
            float _ScreenLightIntensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
                float3 viewDir : TEXCOORD3;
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

            // Metal-safe Henyey-Greenstein style Mie forward scattering approximation (zero pow).
            float mieScatter(float cosTheta, float g)
            {
                float g2 = g * g;
                float denom = max(0.08, 1.0 + g2 - 2.0 * g * cosTheta);
                float inv = 1.0 / denom;
                return (1.0 - g2) * inv * sqrt(inv) * 0.14;
            }

            float2 DirToEquirectUV(float3 dir)
            {
                float u = atan2(dir.x, dir.z) * 0.15915494 + 0.5;
                float v = asin(clamp(dir.y, -1.0, 1.0)) * 0.31830989 + 0.5;
                return float2(u, v);
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldPos = wp;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                float3 vd = wp - _WorldSpaceCameraPos;
                o.viewDir = normalize(vd + float3(0.0, 0.0001, 0.0));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float t = _Time.y;
                float fx = saturate(_EffectIntensity);
                float3 projVec = i.worldPos - _SceneOrigin.xyz;
                float projLen = max(0.001, length(projVec));
                float3 projDir = projVec / projLen;
                float2 uv = _UseProjection > 0.5 ? DirToEquirectUV(projDir) : i.uv;

                float3 dir = normalize(i.viewDir + float3(0.0, 0.0001, 0.0));
                float3 nrm = normalize(i.worldNormal + float3(0.0, 0.0001, 0.0));
                float3 lightDir = normalize(_ScatDir.xyz + float3(0.0, 0.001, 0.0));
                float cosTheta = clamp(dot(dir, lightDir), -1.0, 1.0);
                float depthDist = length(i.worldPos - _WorldSpaceCameraPos);

                // Subtle atmospheric horizon refraction ONLY for Sunset heat haze (Ocean stays crisp).
                if (_SceneMode > 2.5 && _SceneMode < 3.5 && fx > 0.01)
                {
                    float dhR = (uv.y - 0.50) * 14.0;
                    float refBand = exp(-(dhR * dhR));
                    float shim = sin(uv.x * 90.0 + t * 2.2) * cos(uv.y * 120.0 - t * 1.4);
                    uv.x = frac(uv.x + shim * 0.00045 * refBand * fx);
                    uv.y = clamp(uv.y + shim * 0.00035 * refBand * fx, 0.0, 1.0);
                }

                fixed4 col = tex2D(_BaseMap, uv);
                float3 rgb = col.rgb;

                // Subtle ambient grounding occlusion near lower proxy surfaces (adds depth contrast).
                if (_UseProjection > 0.5 && fx > 0.01)
                {
                    float groundAO = lerp(0.84, 1.0, saturate((i.worldPos.y - _SceneOrigin.y + 2.1) * 0.55));
                    rgb *= groundAO;
                }

                if (fx > 0.01)
                {
                    float elev = dir.y;
                    float rayleighHorizon = exp(-(elev * 3.8) * (elev * 3.8));
                    float depthFog = saturate((depthDist - 3.0) / 18.0);

                    if (_SceneMode > 0.5 && _SceneMode < 1.5)
                    {
                        // Ocean: clean 4K water/sky projection + gentle high clouds + coastal Rayleigh/Mie glow.
                        if (uv.y > 0.48)
                        {
                            float skyMask = saturate((uv.y - 0.48) * 3.2) * saturate((0.97 - uv.y) * 4.0);
                            float c1 = fbmWrap(uv.x, uv.y, 1.7, 5.5, t * 0.04);
                            float c2 = fbmWrap(uv.x, uv.y, 3.0, 9.0, t * 0.025 + 1.2);
                            float cloudAlpha = smoothstep(0.50, 0.82, 0.65 * c1 + 0.35 * c2) * skyMask * 0.22 * fx;
                            rgb = lerp(rgb, float3(0.96, 0.98, 1.0), cloudAlpha);
                        }
                        float mie = mieScatter(cosTheta, 0.58) * saturate(0.35 + elev * 1.4) * fx;
                        rgb += float3(1.0, 0.92, 0.78) * min(mie, 0.22);
                        rgb = lerp(rgb, float3(0.76, 0.86, 0.94), rayleighHorizon * depthFog * 0.20 * fx);
                    }
                    else if (_SceneMode > 1.5 && _SceneMode < 2.5)
                    {
                        // Rainforest: true depth-based volumetric 2-layer canopy fog + Mie scatter + crepuscular shafts.
                        float dmLow = (uv.y - 0.44) * 5.6;
                        float dmMid = (uv.y - 0.53) * 4.0;
                        float fogLowBand = exp(-(dmLow * dmLow));
                        float fogMidBand = exp(-(dmMid * dmMid));
                        float fNear = fbmWrap(uv.x, uv.y, 1.3, 3.8, t * 0.055);
                        float fFar = fbmWrap(uv.x, uv.y, 2.4, 6.2, -t * 0.032 + 0.9);
                        float volDensity = saturate(
                            smoothstep(0.28, 0.78, fNear) * fogLowBand * 0.42
                            + smoothstep(0.35, 0.82, fFar) * fogMidBand * 0.30
                        ) * lerp(0.55, 1.15, depthFog) * fx;

                        float ang = uv.x * 6.2831853;
                        float shaftNoise = sin(ang * 7.0 + uv.y * 10.0 - t * 0.12) * 0.5 + 0.5;
                        float shaftMask = saturate((uv.y - 0.45) * 3.0) * saturate((0.92 - uv.y) * 2.5);
                        float shafts = shaftNoise * shaftNoise * shaftMask * 0.11 * fx;

                        float mie = mieScatter(cosTheta, 0.50) * volDensity;
                        float3 fogCol = lerp(float3(0.58, 0.70, 0.67), float3(0.84, 0.93, 0.85), saturate(mie * 2.2));
                        rgb = lerp(rgb, fogCol, saturate(volDensity * 0.80));
                        rgb += float3(0.82, 0.94, 0.78) * (shafts + min(mie, 0.16));
                    }
                    else if (_SceneMode > 2.5 && _SceneMode < 3.5)
                    {
                        // Sunset: Rayleigh/Mie scattering + warm glowing clouds + subtle depth aerial haze.
                        float pulse = 0.88 + 0.12 * sin(t * 0.42);
                        float mie = mieScatter(cosTheta, 0.66) * saturate(0.55 - abs(elev) * 0.8) * fx;
                        rgb += float3(1.0, 0.52, 0.20) * (rayleighHorizon * 0.18 * pulse * fx + min(mie, 0.30));
                        if (uv.y > 0.48)
                        {
                            float sMask = saturate((uv.y - 0.48) * 3.2);
                            float sc = fbmWrap(uv.x, uv.y, 1.5, 4.8, t * 0.032);
                            float cGlow = smoothstep(0.46, 0.80, sc) * sMask * 0.24 * fx;
                            rgb = lerp(rgb, float3(1.0, 0.68, 0.40), cGlow);
                        }
                    }
                    else if (_SceneMode > 3.5 && _SceneMode < 4.5)
                    {
                        // Cinema Hall: warm volumetric projector cone + subtle auditorium haze.
                        float dx = (uv.x - 0.5) * 4.6;
                        float dy = (uv.y - 0.54) * 3.0;
                        float cone = exp(-(dx * dx)) * exp(-(dy * dy));
                        float dustMod = 0.85 + 0.15 * fbmWrap(uv.x, uv.y, 2.0, 8.0, t * 0.14);
                        float flicker = 0.93 + 0.07 * sin(t * 2.3) * sin(t * 0.8);
                        rgb += float3(1.0, 0.87, 0.68) * cone * dustMod * 0.11 * flicker * fx;
                    }
                    else if (_SceneMode > 4.5 && _SceneMode < 5.5)
                    {
                        // Night Sky: crisp star twinkle + indigo airglow + thin nocturnal horizon mist.
                        float lum = dot(rgb, float3(0.299, 0.587, 0.114));
                        float starMask = smoothstep(0.42, 0.88, lum) * saturate((uv.y - 0.48) * 4.0);
                        float tw = vnoise(float2(floor(uv.x * 240.0) * 0.13 + t * 1.4, floor(uv.y * 120.0) * 0.17 - t * 1.1));
                        rgb += rgb * starMask * (tw - 0.35) * 0.55 * fx;
                        float mie = mieScatter(cosTheta, 0.55) * saturate(0.35 + elev) * fx;
                        rgb += float3(0.46, 0.60, 0.92) * min(mie, 0.14);
                        float dn = (uv.y - 0.46) * 6.5;
                        float nMistBand = exp(-(dn * dn));
                        float nMist = smoothstep(0.38, 0.82, fbmWrap(uv.x, uv.y, 1.8, 5.0, t * 0.025)) * nMistBand * depthFog * 0.22 * fx;
                        rgb = lerp(rgb, float3(0.18, 0.24, 0.36), nMist);
                    }
                }

                // Live movie-screen bounce lighting onto 3D proxy geometry (Cinema Hall seats/walls/floor).
                if (_ScreenLightIntensity > 0.01)
                {
                    float3 toLight = _ScreenLightPos.xyz - i.worldPos;
                    float distSq = dot(toLight, toLight) + 1.5;
                    float3 ldir = toLight * rsqrt(distSq);
                    float ndotl = saturate(dot(nrm, ldir) * 0.7 + 0.3);
                    float atten = 12.0 / distSq;
                    rgb += _ScreenLightColor.rgb * ndotl * atten * _ScreenLightIntensity * 0.38;
                }

                rgb *= _BaseColor.rgb;
                return fixed4(saturate(rgb), _BaseColor.a);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Texture"
}

Shader "CardboardXR/VolumetricLightRay"
{
    Properties
    {
        _RayColor ("Ray Color", Color) = (1.0, 0.92, 0.72, 1.0)
        _Intensity ("Ray Intensity", Range(0, 1)) = 0.35
        _Opacity ("Master Opacity", Range(0, 1)) = 1.0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+12" "IgnoreProjector" = "True" }
        LOD 100
        Cull Off
        ZWrite Off
        Blend SrcAlpha One

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _RayColor;
            float _Intensity;
            float _Opacity;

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
                float3 worldNormal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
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
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 vd = _WorldSpaceCameraPos - wp;
                o.viewDir = normalize(vd + float3(0.0, 0.0001, 0.0));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float fx = saturate(_Intensity) * saturate(_Opacity);
                if (fx < 0.005)
                    return fixed4(0, 0, 0, 0);

                // uv.y = 0 at the sun/light origin, 1 at the far diffused tail.
                float axialIn = smoothstep(0.0, 0.08, i.uv.y);
                float axialOut = smoothstep(1.0, 0.12, i.uv.y);
                float axialFade = axialIn * axialOut;

                // Soft Fresnel edge fade so cone sides never look sharp (zero pow).
                float3 n = normalize(i.worldNormal + float3(0.0, 0.0001, 0.0));
                float3 v = normalize(i.viewDir + float3(0.0, 0.0001, 0.0));
                float fres = abs(dot(n, v));
                float f = saturate(fres * 1.15);
                float edgeSoft = f * f;

                // Gentle drifting dust/mist shimmer inside the volumetric beam.
                float t = _Time.y;
                float dust = 0.72 + 0.28 * vnoise(float2(i.uv.x * 5.0 + t * 0.06, i.uv.y * 4.0 - t * 0.12));

                float alpha = saturate(axialFade * edgeSoft * dust * fx);
                return fixed4(_RayColor.rgb, alpha);
            }
            ENDCG
        }
    }
    FallBack Off
}

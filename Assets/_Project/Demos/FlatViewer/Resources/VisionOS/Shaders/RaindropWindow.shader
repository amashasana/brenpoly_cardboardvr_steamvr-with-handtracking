Shader "CardboardXR/RaindropWindow"
{
    Properties
    {
        _Intensity ("Rain Intensity", Range(0, 1)) = 1
        _Speed ("Drop Speed", Range(0.2, 2.0)) = 0.75
        _DropColor ("Specular Highlight", Color) = (0.86, 0.94, 1.0, 0.48)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "IgnoreProjector" = "True" }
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

            float _Intensity;
            float _Speed;
            fixed4 _DropColor;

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

            float N21(float2 p)
            {
                p = frac(p * float2(123.34, 345.45));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            float RainLayer(float2 uv, float t, float scaleX, float scaleY)
            {
                float2 aspect = float2(scaleX, scaleY);
                float2 st = uv * aspect;
                float2 id = floor(st);
                float2 gv = frac(st) - 0.5;

                float n = N21(id);
                float tOff = t + n * 6.2831;

                // Smooth downward slip with gentle horizontal wobble.
                float y = -sin(tOff + sin(tOff + sin(tOff) * 0.5)) * 0.43;
                float x = (n - 0.5) * 0.72 + sin(st.y * 8.0 + n * 12.0) * 0.04;
                float2 dropPos = float2(x, y);

                float d = length((gv - dropPos) * float2(1.0, 1.8));
                float mainDrop = smoothstep(0.14, 0.04, d);

                // Slim wet trail above the moving droplet.
                float trailY = saturate((gv.y - dropPos.y) * 2.2);
                float trailMask = step(dropPos.y, gv.y) * (1.0 - trailY);
                float trailWidth = smoothstep(0.065, 0.0, abs(gv.x - x));
                float trailBeads = smoothstep(0.22, 0.08, length(float2(gv.x - x, frac(gv.y * 4.0) - 0.5) * float2(1.4, 1.0)));
                float trail = trailMask * (trailWidth * 0.35 + trailBeads * 0.35);

                // Crisp specular glint near upper-left of each bead.
                float glint = smoothstep(0.065, 0.01, length((gv - dropPos - float2(-0.02, 0.03)) * float2(1.2, 2.0)));

                return saturate(mainDrop * 0.85 + trail * 0.55 + glint * 0.65);
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float fx = saturate(_Intensity);
                if (fx < 0.01)
                    return fixed4(0, 0, 0, 0);

                float t = _Time.y * _Speed;
                // Keep center of video slightly clearer while beads slide richly along edges & upper frame.
                float edgeBoost = 0.52 + 0.48 * saturate(length((i.uv - 0.5) * float2(1.6, 1.4)));

                float layer1 = RainLayer(i.uv, t, 14.0, 4.2);
                float layer2 = RainLayer(i.uv + float2(0.37, 0.19), t * 1.25 + 1.7, 22.0, 6.5) * 0.65;

                float drops = saturate(layer1 + layer2) * edgeBoost;
                float alpha = drops * _DropColor.a * fx;
                return fixed4(_DropColor.rgb, alpha);
            }
            ENDCG
        }
    }
    FallBack Off
}

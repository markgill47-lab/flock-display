Shader "FlockDisplay/BoidPoints"
{
    Properties
    {
        _Size      ("Quad size (world units)", Float) = 0.35
        _Intensity ("Intensity", Float) = 1.5
        _HueShift  ("Hue shift with speed", Float) = 0.12
        _MinPixels ("Minimum size (pixels)", Float) = 1.5
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "BoidPoints"

            Blend One One, Zero One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "BoidTypes.hlsl"

            StructuredBuffer<Boid>          _Boids;
            StructuredBuffer<SpeciesParams> _Species;

            float _Size;
            float _Intensity;
            float _HueShift;
            float _Saturation;
            float _SpeedScale;
            float _SizeMin;
            float _SizeMax;
            float _MinPixels;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 color      : TEXCOORD1;
            };

            static const float2 kCorners[6] =
            {
                float2(-1, -1), float2(1, -1), float2(1, 1),
                float2(-1, -1), float2(1, 1), float2(-1, 1)
            };

            Varyings Vert(uint vertexID : SV_VertexID)
            {
                uint boidIndex = vertexID / 6u;
                uint corner    = vertexID - boidIndex * 6u;

                Boid          b  = _Boids[boidIndex];
                SpeciesParams sp = _Species[b.species];

                // Hue shifts with speed.
                float speed = length(b.velocity) / max(_SpeedScale, 1e-5);
                float t     = saturate((speed - sp.minSpeed) / max(sp.maxSpeed - sp.minSpeed, 1e-5));
                float hue   = frac(sp.baseHue + _HueShift * (t - 0.5));
                float3 rgb  = HsvToRgb(float3(hue, _Saturation, 1.0));

                // Build the quad in view space. HDRP view matrices are camera-relative.
                float3 positionVS = TransformWorldToView(GetCameraRelativePositionWS(b.position));
                float  depth      = max(-positionVS.z, 1e-4);

                // Clamp to a minimum on-screen size; scale intensity down by the same area ratio.
                float pixelsPerUnit = abs(UNITY_MATRIX_P._m11) * _ScreenSize.y * 0.5 / depth;
                // Each boid keeps one size for its whole life, from its identity. Squaring the random
                // value gives many small boids and a few large ones.
                float sizeRandom    = (b.pad >> 8) * (1.0 / 16777216.0);
                float size          = _Size * lerp(min(_SizeMin, _SizeMax), max(_SizeMin, _SizeMax), sizeRandom * sizeRandom);
                float intensity     = _Intensity;
                float minSize       = _MinPixels / pixelsPerUnit;
                if (size < minSize)
                {
                    intensity *= (size * size) / (minSize * minSize);
                    size = minSize;
                }

                positionVS.xy += kCorners[corner] * (size * 0.5);

                Varyings o;
                o.positionCS = TransformWViewToHClip(positionVS);
                o.uv         = kCorners[corner];
                o.color      = rgb * intensity * GetCurrentExposureMultiplier();
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                // Soft radial falloff, shifted so it reaches zero at the quad edge.
                float r2      = dot(i.uv, i.uv);
                float falloff = max(exp(-4.0 * r2) - 0.0183156, 0.0);
                return float4(i.color * falloff, 0.0);
            }
            ENDHLSL
        }
    }
}

// Irregular reentry soot blotches (Falcon-style char), not a solid wrap.
// Uses the same growing-clump approach as WeatherDrivenSolarPanel dust,
// projected onto a seamless cylindrical unwrap of the tank surface.
Shader "ReentrySoot/MottledSoot"
{
    Properties
    {
        _Color ("Soot Color", Color) = (0.03, 0.027, 0.024, 1)
        _SootAmount ("Soot Amount", Range(0, 1)) = 0
        _MaxOpacity ("Maximum Opacity", Range(0, 1)) = 0.82
        _Seed ("Seed", Float) = 0
        _Flow ("Object Flow", Vector) = (0, 0, 1, 0)
        _Windward ("Windward", Vector) = (1, 0, 0, 0)
        _Axis ("Object Axis", Vector) = (0, 1, 0, 0)
        _NoiseScale ("Noise Scale", Float) = 2.4
        _LightScale ("Light Scale", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+80"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Back
            ZWrite Off
            ZTest LEqual
            Offset -1, -1

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Color;
            float _SootAmount;
            float _MaxOpacity;
            float _Seed;
            float4 _Flow;
            float4 _Windward;
            float4 _Axis;
            float _NoiseScale;
            float _LightScale;

            // Circumference period of the unwrap (in clump-grid units).
            static const float kWrapU = 8.0;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 objectPos : TEXCOORD0;
                float3 objectNormal : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.objectPos = v.vertex.xyz;
                o.objectNormal = v.normal;
                return o;
            }

            float hash21(float2 value)
            {
                value = frac(value * float2(127.1, 311.7) + _Seed * 0.017);
                value += dot(value, value.yx + 19.19);
                return frac(value.x * value.y * 43758.5453);
            }

            float2 hash22(float2 value)
            {
                return float2(
                    hash21(value + float2(17.17, 43.71)),
                    hash21(value + float2(91.73, 12.37)));
            }

            float2 wrapCellX(float2 cell)
            {
                cell.x = cell.x - floor(cell.x / kWrapU) * kWrapU;
                if (cell.x < 0.0)
                {
                    cell.x += kWrapU;
                }
                return cell;
            }

            float valueNoise(float2 value)
            {
                float2 cell = floor(value);
                float2 local = frac(value);
                local = local * local * local * (local * (local * 6.0 - 15.0) + 10.0);

                float2 c00 = wrapCellX(cell);
                float2 c10 = wrapCellX(cell + float2(1, 0));
                float2 c01 = wrapCellX(cell + float2(0, 1));
                float2 c11 = wrapCellX(cell + float2(1, 1));

                float bottom = lerp(hash21(c00), hash21(c10), local.x);
                float top = lerp(hash21(c01), hash21(c11), local.x);
                return lerp(bottom, top, local.y);
            }

            float fbm(float2 value)
            {
                float noise = 0.0;
                float amplitude = 0.5;
                float2 offset = float2(_Seed * 0.13, _Seed * 0.29);
                for (int i = 0; i < 5; i++)
                {
                    noise += valueNoise(value + offset) * amplitude;
                    value = mul(float2x2(1.2, 0.55, -0.55, 1.2), value) * 2.02;
                    offset += float2(13.1, 8.7);
                    amplitude *= 0.5;
                }
                return saturate(noise);
            }

            // Irregular blotch: always elongated along V (rocket axis / reentry flow).
            float clumpDistance(
                float2 delta,
                float2 cell,
                float2 salt,
                float sharpness,
                float edgeNoise)
            {
                // Small random tilt only — keep stains mostly vertical, not sideways blobs.
                float tilt = (hash21(cell + salt + float2(5.1, 19.7)) - 0.5) * 0.55;
                float st = sin(tilt);
                float ct = cos(tilt);
                float2 local = float2(delta.x * ct - delta.y * st, delta.x * st + delta.y * ct);
                // Compress around circumference, stretch along tank axis → up/down soot.
                local.x *= lerp(1.55, 2.35, hash21(cell + salt + float2(3.3, 71.0)));
                local.y *= lerp(0.22, 0.42, hash21(cell + salt + float2(37.1, 9.7)));

                float roundDistance = length(local);
                float diamondDistance = (abs(local.x) + abs(local.y)) * 0.78;
                float distance = lerp(roundDistance, diamondDistance, sharpness * 0.45);
                distance += (edgeNoise - 0.5) * lerp(0.20, 0.08, sharpness);
                return distance;
            }

            float growingClumpLayer(
                float2 position,
                float progress,
                float2 salt,
                float occupancy,
                float birthStart,
                float birthSpan,
                float sharpness)
            {
                float2 warp = float2(
                    fbm(position * 0.28 + salt + 2.6),
                    fbm(position * 0.28 + salt + 19.4));
                position += (warp - 0.5) * lerp(0.40, 0.20, sharpness);

                float edgeNoise = fbm(position * 1.65 + salt * 0.17 + 41.7);
                float coverage = 0.0;
                float2 baseCell = floor(position);

                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 cell = wrapCellX(baseCell + float2(x, y));
                        float enabled = 1.0 - step(
                            occupancy,
                            hash21(cell + salt + float2(13.7, 93.1)));
                        float2 center = cell + lerp(
                            0.06,
                            0.94,
                            hash22(cell + salt + float2(29.3, 7.1)));

                        // Shortest wrapped delta on U.
                        float2 delta = position - center;
                        delta.x -= kWrapU * round(delta.x / kWrapU);

                        float birthRandom = hash21(cell + salt + float2(61.7, 117.3));
                        float birth = birthStart + pow(birthRandom, 1.2) * birthSpan;
                        float deltaProgress = progress - birth;
                        float age = saturate(deltaProgress / max(1.0 - birth, 0.001));
                        float grown = age * age * (3.0 - 2.0 * age);
                        float active = smoothstep(0.0, 0.02, deltaProgress);
                        float maxRadius = lerp(
                            0.42,
                            0.78,
                            hash21(cell + salt + float2(101.9, 3.7)));
                        float radius = lerp(0.03, maxRadius, grown);
                        float distance = clumpDistance(
                            delta,
                            cell,
                            salt,
                            sharpness,
                            edgeNoise);
                        float softness = lerp(0.18, 0.08, sharpness);
                        float blob = 1.0 - smoothstep(
                            radius - softness,
                            radius + softness,
                            distance);
                        coverage = max(coverage, blob * active * enabled);
                    }
                }
                return saturate(coverage);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float soot = saturate(_SootAmount);
                if (soot < 0.008)
                {
                    discard;
                }

                float3 axis = normalize(_Axis.xyz + 1e-5);
                float3 flow = normalize(_Flow.xyz + 1e-5);
                float3 n = normalize(i.objectNormal);

                // Cylinder unwrap: U around, V along tank (seamless via wrap).
                float3 tangent = cross(axis, flow);
                if (dot(tangent, tangent) < 1e-6)
                {
                    tangent = cross(axis, float3(1, 0, 0));
                }
                if (dot(tangent, tangent) < 1e-6)
                {
                    tangent = cross(axis, float3(0, 0, 1));
                }
                tangent = normalize(tangent);
                float3 bitangent = cross(tangent, axis);

                float axial = dot(i.objectPos, axis);
                float3 radial = i.objectPos - axis * axial;
                float ang = atan2(dot(radial, bitangent), dot(radial, tangent));
                float u = (ang / 6.2831853 + 0.5) * kWrapU;
                float scale = max(_NoiseScale, 0.5);
                // Keep V = tank axis so clumps stay vertical (reentry flow direction).
                float v = axial * scale * 2.2;
                float2 surfaceUv = float2(u, v);

                // Offset only — never rotate, or vertical reentry stains become sideways.
                float2 sampleUv = surfaceUv + float2(
                    hash21(float2(53.7, 101.3)) * kWrapU,
                    (hash21(float2(11.1, 77.7)) - 0.5) * 3.5);
                sampleUv.x = sampleUv.x - floor(sampleUv.x / kWrapU) * kWrapU;

                // Coverage timeline: sparse irregular blotches → denser, always leave gaps.
                float early = smoothstep(0.06, 0.45, soot);
                float late = smoothstep(0.45, 1.00, soot);
                float progress = early * 0.30 + late * 0.70;

                // Soft windward: more blotches on the heated side, never a painted wall.
                float3 wind = normalize(_Windward.xyz + 1e-5);
                float windward = pow(saturate(dot(n, wind) * 0.5 + 0.5), 0.55);
                float sideBias = lerp(0.35, 1.05, windward);

                // Large soft charcoal stains.
                float roundCoverage = growingClumpLayer(
                    sampleUv * 0.85,
                    progress,
                    float2(11.7, 83.1),
                    lerp(0.78, 0.52, progress),
                    0.00,
                    0.82,
                    0.12);

                // Smaller sharper flecks / broken edges.
                float sharpCoverage = growingClumpLayer(
                    sampleUv * 1.35 + float2(2.7, 5.1),
                    progress,
                    float2(97.3, 157.1),
                    lerp(0.88, 0.62, progress),
                    0.05,
                    0.80,
                    0.48);

                // Vertical filaments reinforce up/down reentry streaking.
                float filaments = fbm(float2(sampleUv.x * 1.35, sampleUv.y * 0.28) + 8.3);
                filaments = pow(saturate(filaments), lerp(4.6, 2.4, progress)) * 0.42;

                float coverage = max(roundCoverage, sharpCoverage * 0.9);
                coverage = max(coverage, filaments * max(roundCoverage, 0.35));
                coverage *= sideBias;

                // Explicitly forbid sealing into a full black hood.
                coverage = min(coverage, lerp(0.55, 0.88, progress));
                coverage *= smoothstep(0.05, 0.14, soot);

                // Interior tone variation (soot isn't flat ink).
                float speck = fbm(sampleUv * 2.4 + 11.2);
                float density = lerp(0.62, 1.0, speck);

                float clumpOpacity = lerp(0.55, 0.95, sqrt(progress));
                float alpha = saturate(
                    coverage * clumpOpacity * saturate(_MaxOpacity) * density);
                clip(alpha - 0.02);

                float light = lerp(0.72, 1.0, saturate(_LightScale));
                float3 rgb = _Color.rgb * light * lerp(0.55, 0.95, density);
                return fixed4(rgb, alpha);
            }
            ENDCG
        }
    }

    FallBack Off
}

Shader "CONFLiCTUSS/Iridescent Crystal"
{
    Properties
    {
        _BaseTint ("Base Glass Tint", Color) = (0.92, 0.98, 1, 1)
        _Opacity ("Face Opacity", Range(0, 1)) = 0.08
        _EdgeOpacity ("Grazing Angle Opacity", Range(0, 1)) = 0.32
        _ColorStrength ("Iridescent Tint Strength", Range(0, 1)) = 0.75
        _HueOffset ("Hue Offset", Range(0, 1)) = 0.42
        _HueShift ("Angular Hue Travel", Range(-1, 2)) = 0.85
        _HueBias ("Red-Dominant Hue Bias", Range(0, 0.85)) = 0
        _Saturation ("Colour Saturation", Range(0, 1)) = 0.8
        _FresnelPower ("Edge Falloff", Range(0.5, 8)) = 3
        _ReflectionStrength ("Environment Reflection", Range(0, 2)) = 0.6
        _Smoothness ("Smoothness", Range(0, 1)) = 0.94
        _HighlightStrength ("Light Highlight Strength", Range(0, 2)) = 0.75
        _EmissionStrength ("Emission Strength", Range(0, 4)) = 0
        _GrainStrength ("Surface Grit", Range(0, 1)) = 0
        _GrainScale ("Grain Density (Object Space)", Range(1, 200)) = 65
        [Toggle] _Faceted ("Flat Polygon Faces", Float) = 1
}
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Name "CrystalForward"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #define _SURFACE_TYPE_TRANSPARENT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseTint;
                float _Opacity, _EdgeOpacity, _ColorStrength, _HueOffset;
                float _HueShift, _HueBias, _Saturation, _FresnelPower, _ReflectionStrength;
                float _Smoothness, _HighlightStrength, _EmissionStrength, _Faceted;
                float _GrainStrength, _GrainScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fogFactor = ComputeFogFactor(position.positionCS.z);
                return output;
            }
            half3 HueColour(float hue)
            {
                float3 rgb = saturate(abs(frac(hue + float3(0, 2.0/3.0, 1.0/3.0)) * 6 - 3) - 1);
                return lerp(half3(1, 1, 1), rgb, _Saturation);
            }
            void AccumulateCrystalLight(Light light, float3 normal, float3 view, float specPower,
                                        inout half3 illumination, inout half3 highlights)
            {
                #ifdef _LIGHT_LAYERS
                if (!IsMatchingLightLayer(light.layerMask, GetMeshRenderingLayer())) return;
                #endif
                half ndl = saturate(dot(normal, light.direction));
                half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation * ndl);
                illumination += radiance;
                float3 halfVector = SafeNormalize(view + light.direction);
                highlights += radiance * pow(saturate(dot(normal, halfVector)), specPower);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float3 normal = normalize(input.normalWS);
                if (_Faceted > 0.5)
                {
                    float3 faceNormal = cross(ddy(input.positionWS), ddx(input.positionWS));
                    float faceLength = dot(faceNormal, faceNormal);
                    if (faceLength > 1e-16) normal = faceNormal * rsqrt(faceLength);
                }
                // Orient both sides toward the viewer so single sheets work too.
                if (dot(normal, view) < 0) normal = -normal;
                float ndv = saturate(dot(normal, view));
                float edge = pow(1 - ndv, _FresnelPower);
                // Thin-film-inspired optical path: colour changes with angle, not time or UVs.
                float opticalPath = sqrt(max(0.0, 1 - (1 - ndv * ndv) / (1.45 * 1.45)));
                float angularTravel = (1 - opticalPath) / (1 - sqrt(1 - 1 / (1.45 * 1.45)));
                float hueTravel = _HueBias > 0 ? smoothstep(_HueBias, 1.0, angularTravel) : angularTravel;
                half3 spectrum = HueColour(_HueOffset + hueTravel * _HueShift);
                // Object-space grain stays attached to the crystal as it moves.
                float3 grainPosition = TransformWorldToObject(input.positionWS) * _GrainScale;
                float3 grainCell = floor(grainPosition);
                float grain = frac(sin(dot(grainCell, float3(127.1, 311.7, 74.7))) * 43758.5453);
                // Fade subpixel grain rather than allowing distant crystals to shimmer.
                float footprint = max(length(ddx(grainPosition)), length(ddy(grainPosition)));
                float grit = _GrainStrength * (1 - smoothstep(0.5, 2.0, footprint));
                float grainVariation = (grain - 0.5) * grit;
                half3 tint = _BaseTint.rgb * lerp(half3(1, 1, 1), spectrum, _ColorStrength);
                tint *= 1 + grainVariation * 0.55;
                half alpha = saturate(lerp(_Opacity, _EdgeOpacity, edge) * (1 + grainVariation * 0.35));
                float fresnel = 0.04 + 0.96 * edge;
                float surfaceSmoothness = saturate(_Smoothness - grit * grain * 0.3);
                half3 reflection = GlossyEnvironmentReflection(reflect(-view, normal), 1 - surfaceSmoothness, 1);
                float specPower = exp2(3 + 10 * surfaceSmoothness);
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                half3 illumination = max(SampleSH(normal), half3(0, 0, 0));
                half3 highlights = 0;
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS), input.positionWS, half4(1, 1, 1, 1));
                AccumulateCrystalLight(mainLight, normal, view, specPower, illumination, highlights);
                #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
                    // Evaluate per pixel even when the pipeline selects vertex lights:
                    // thin polygon veins and crystal tips need local light falloff.
                    uint pixelLightCount = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                        [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                        {
                            CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                            Light light = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                            AccumulateCrystalLight(light, normal, view, specPower, illumination, highlights);
                        }
                    #endif
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                        AccumulateCrystalLight(light, normal, view, specPower, illumination, highlights);
                    LIGHT_LOOP_END
                #endif
                half3 reflectedTint = lerp(half3(1, 1, 1), spectrum, _ColorStrength * 0.5);
                half3 colour = tint * illumination * alpha;
                // Reflections must not act as an independent glow in unlit regions.
                half reflectionVisibility = saturate(max(illumination.r, max(illumination.g, illumination.b)));
                colour += reflection * reflectedTint * fresnel * _ReflectionStrength * reflectionVisibility;
                colour += highlights * fresnel * _HighlightStrength;
                colour += spectrum * (_EmissionStrength * alpha);
                // Keep physical opacity: in darkness the surface is black, not invisible glass.
                return half4(colour, alpha);
}
            ENDHLSL
        }
    }
    FallBack Off
}

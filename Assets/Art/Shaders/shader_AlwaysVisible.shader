
Shader "Custom/shader_AlwaysVisible"
{
    Properties
    {
        _BaseColor("Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Name "shader_AlwaysVisible"

            Tags
            {
                "LightMode" = "SRPDefaultUnlit"
            }

            // Renders the indicator regardless of scene depth.
            ZTest Always

            // Prevents the indicator from writing to the depth buffer.
            ZWrite Off

            // Enables standard alpha transparency.
            Blend SrcAlpha OneMinusSrcAlpha

            Cull Off

            HLSLPROGRAM

            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                // Converts object-space vertices into clip-space coordinates.
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);

                // Preserves LineRenderer vertex colors.
                output.color = input.color * _BaseColor;

                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return input.color;
            }

            ENDHLSL
        }
    }
}

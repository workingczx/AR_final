Shader "Endoscope/Monitor"
{
    Properties { _MainTex ("Feed", 2D) = "black" {} _Circular ("Circular", Float) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Circular;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Output vert(Input input)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Output,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = UnityObjectToClipPos(input.vertex);
                o.uv = input.uv;
                return o;
            }
            float4 frag(Output input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 p = 2 * (input.uv-.5);
                float radius = length(p * float2(1.333333,1));
                if (_Circular > .5) clip(1-radius);
                float vignette = _Circular > .5 ? smoothstep(.57,1,radius) :
                    smoothstep(.45,1.3,length(p));
                return float4(tex2D(_MainTex,input.uv).rgb * (1-.30*vignette),1);
            }
            ENDCG
        }
    }
}

Shader "Endoscope/Surface"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Image", 2D) = "white" {}
        _Tip ("Tip", Vector) = (0,0,0,0)
        _WindowRadius ("Window radius", Float) = .012
        _WindowOpacity ("Window opacity", Range(0,1)) = .22
        _AnatomyDisplay ("Anatomy display", Float) = 1
        _WindowEnabled ("Anatomy window enabled", Float) = 1
        _InternalSeeThrough ("Internal see-through enabled", Float) = 0
        _PhysicalPortal ("Physical cutaway portal", Float) = 0
        _Mode ("Mode", Float) = 0
        _ViewCutaway ("View cutaway enabled", Float) = 0
        _ContextLayer ("CT layer", Float) = 0
        _LensLight ("Lens light intensity", Float) = 1
        _LensForward ("Lens forward", Vector) = (0,0,1,0)
        _Cull ("Cull mode", Float) = 0
        _ColorMask ("Color mask", Float) = 15
        _DepthWrite ("Depth write", Float) = 0
        _DepthTest ("Depth test", Float) = 4
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull [_Cull]
            ZWrite [_DepthWrite]
            ColorMask [_ColorMask]
            ZTest [_DepthTest]
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Color, _Tip, _LensForward;
            float _LensLight, _ContextLayer, _ViewCutaway;
            float _WindowRadius, _WindowOpacity, _Mode, _WindowEnabled, _InternalSeeThrough, _PhysicalPortal, _AnatomyDisplay;
            struct Input { float4 vertex : POSITION; float3 normal : NORMAL;
                float2 uv : TEXCOORD0; float3 headMm : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 clip : SV_POSITION; float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float3 local : TEXCOORD3; float3 headMm : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO };
            Output vert(Input input)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Output, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = UnityObjectToClipPos(input.vertex);
                o.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(input.normal);
                o.uv = input.uv;
                o.local = input.vertex.xyz;
                o.headMm = input.headMm;
                return o;
            }
            float4 frag(Output input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                if (_Mode > 4.5) return float4(_Color.rgb,1); // Opaque backing masks physical passthrough.
                if (_Mode > 3.5) return tex2D(_MainTex,input.uv);
                if (_Mode > 2.5) return _Color;
                if (_PhysicalPortal > .5)
                {
                    // Each eye uses its own view ray. Keep only the back half of the real
                    // patient mesh inside the aperture; never substitute a generic cavity.
                    float3 ray = normalize(input.world - _WorldSpaceCameraPos.xyz);
                    float3 offset = _WorldSpaceCameraPos.xyz - _Tip.xyz;
                    float centerDepth = -dot(offset,ray);
                    float halfChordSquared = centerDepth*centerDepth - dot(offset,offset) + _WindowRadius*_WindowRadius;
                    clip(halfChordSquared);
                    float depth = dot(input.world - _WorldSpaceCameraPos.xyz,ray);
                    clip(depth-centerDepth);
                    clip(centerDepth + sqrt(max(0,halfChordSquared)) - depth);
                }
                float distanceToWindow = length(input.world - _Tip.xyz);
                float weight = smoothstep(0,.003,_WindowRadius - distanceToWindow) * _WindowEnabled;
                if (_Mode > .5 && _Mode < 1.5)
                {
                    if (_AnatomyDisplay > 1.5) weight = 1;
                    clip(weight - .001);
                    return float4(_Color.rgb,_Color.a * weight);
                }
                float3 direction = _WorldSpaceCameraPos.xyz - input.world;
                float3 normal = normalize(input.normal);
                float3 localMm = input.local * 1000;
                float diffuse = abs(dot(normalize(input.normal),normalize(direction)));
                if (_Mode > 1.5)
                {
                    float radius = length(direction) / .014;
                    float beam = smoothstep(.53,.95,dot(-normalize(direction),normalize(_LensForward.xyz)));
                    float light = _LensLight * (.29 + .71*beam) / (1 + .82*radius*radius);
                    // Millimetre-scale visual variation on the rendered surface only.
                    float micro = sin(dot(localMm,float3(1.8,2.7,1.6))) *
                        sin(dot(localMm,float3(-2.2,1.3,1.6)));
                    float folds = sin(dot(localMm,float3(.36,.51,.43)) + .24*micro);
                    float facing = saturate(diffuse+.032*micro+.025*folds);
                    float shine = (pow(facing,22)*.15 + pow(facing,8)*.067)*light;
                    float hue = sin(dot(localMm,float3(.17,.11,.19)))*.028;
                    float3 mucosa = (_Color.rgb + hue*float3(1,.34,.2)) * (1+.047*folds+.028*micro);
                    float3 tissue = mucosa * (.23 + light * (.26 + .64*facing)) + shine;
                    return float4(tissue,lerp(1,.18,_InternalSeeThrough));
                }
                float alpha = _PhysicalPortal > .5 ? 1 :
                    _AnatomyDisplay < .5 ? .98 : _AnatomyDisplay > 1.5 ? _WindowOpacity :
                    lerp(.9,_WindowOpacity,weight);
                float key = abs(dot(normal,normalize(float3(-.36,.73,-.51))));
                float3 col = _Color.rgb * (.36+.37*key+.27*diffuse);
                bool localView = _AnatomyDisplay > .5 && _AnatomyDisplay < 1.5;
                bool shell = _ContextLayer > 3.5;
                bool dense = _ContextLayer > 1.5 && _ContextLayer < 2.5;
                if (localView && (shell || dense))
                {
                    float3 ray = unity_OrthoParams.w > .5 ? -UNITY_MATRIX_V[2].xyz : -normalize(direction);
                    float3 fromTip = input.world - _Tip.xyz;
                    float axial = dot(fromTip,ray);
                    float projected = length(fromTip-axial*ray);
                    float cutaway = smoothstep(0,.004,_WindowRadius*1.65-projected) *
                        (1-smoothstep(-.003,0,axial)) * _WindowEnabled * _ViewCutaway;
                    float opening = shell ? max(weight,cutaway) : cutaway;
                    float dither = frac(dot(floor(input.clip.xy),float2(.7548777,.5698403)));
                    clip(dither-opening+.0001);
                }
                if (shell)
                {
                    if (_AnatomyDisplay > 1.5)
                    {
                        col = lerp(float3(.61,.74,.78),float3(.81,.91,.92),1-diffuse);
                        alpha = lerp(.09,.15,1-diffuse);
                    }
                    else
                    {
                        // Generic head coordinates are kept solely for procedural shading.
                        float3 head = input.headMm;
                        float front = smoothstep(49,78,head.z);
                        float lip = (1-smoothstep(.5,1,length(float2(head.x/26,(head.y+55)/7)))) * front;
                        float eye = (1-smoothstep(.48,1,length(float2((abs(head.x)-34)/19,(head.y+3)/9)))) * front;
                        float ear = smoothstep(64,85,abs(head.x)) * (1-smoothstep(12,49,abs(head.y+20)));
                        float variation = sin(dot(head,float3(.078,.061,.049)))*.022;
                        float3 skin = _Color.rgb + float3(.055,.009,.004)*ear + variation;
                        skin = lerp(skin,float3(.58,.33,.32),lip*.75);
                        skin = lerp(skin,float3(.48,.38,.36),eye*.51);
                        float softKey = saturate(dot(normal,normalize(float3(-.36,.73,-.51)))*.5+.5);
                        col = skin*(.66+.29*softKey+.05*diffuse);
                        alpha = 1;
                    }
                }
                else if (_ContextLayer > 2.5)
                    alpha = _AnatomyDisplay < .5 ? 0 : _AnatomyDisplay > 1.5 ? .72 : lerp(.035,saturate(.82+(.22-_WindowOpacity)*.35),weight);
                else if (dense)
                    alpha = _AnatomyDisplay > 1.5 ? .35 : weight*.50;
                else if (_ContextLayer > .5)
                    alpha = _AnatomyDisplay > 1.5 ? saturate(.12+(_WindowOpacity-.22)*.4) :
                        lerp(.93,saturate(.04+(_WindowOpacity-.22)*.55),weight);
                clip(alpha-.002);
                return float4(col,alpha);
            }
            ENDCG
        }
    }
}

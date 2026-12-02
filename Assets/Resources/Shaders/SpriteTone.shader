// 11-30 고퀄 캐릭터(용사 제외) 색 톤 - 채도·밝기를 낮춰 어두운 던전 바닥에서 스티커처럼 튀지 않게.
// SpriteAnimator.ToneMaterial 이 Resources.Load 로 읽어 쓴다. 숫자는 SpriteAnimator.ToneSaturation / ToneValue.
Shader "LoopRogue/SpriteTone"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Saturation ("Saturation", Range(0, 1.5)) = 0.85
        _Value ("Value", Range(0, 1.5)) = 0.92
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };

            sampler2D _MainTex;
            fixed4 _Color;
            float _Saturation;
            float _Value;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                float grey = dot(c.rgb, float3(0.299, 0.587, 0.114));
                c.rgb = lerp(grey.xxx, c.rgb, _Saturation) * _Value; // 칠한 색(맞은 번쩍임 등)은 그 뒤에 곱한다
                c *= i.color;
                c.rgb *= c.a;
                return c;
            }
            ENDCG
        }
    }
}

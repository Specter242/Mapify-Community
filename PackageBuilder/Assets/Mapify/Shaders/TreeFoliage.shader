// Mapify's tree mesh shader for TreeImpostor prototypes (Mapify.Editor.TreeRenderer
// draws LOD 0 and LOD 1 with DrawMeshInstanced). Alpha-tested and double-sided,
// with wrapped diffuse light and some translucency for leaves, a per-instance
// color variation, a per-instance dither (_TreeFade) for cross-fading between
// levels, vertex occlusion (vertex color blue), and wind sway (vertex color red:
// branch bend, green: leaf flutter) driven by the global _MapifyTreeWind.
// It has a deferred pass: Derail Valley renders non-VR cameras with deferred
// shading, and a forward-only object there is missing from the G-buffer depth that
// the camera depth texture copies, so the game's depth-based effects (ambient
// occlusion, frustum shadows, fog) shade it as whatever lies behind it, and the
// trees look see-through. Deferred uses plain Lambert light (no wrap or
// translucency); forward cameras (VR, the forward option) keep the leaf lighting.
// Thin leaves also pass on part of the sky light falling on their far side
// (_AmbientTransmission, 0 by default), so shaded leaves under a crown are not lit
// by the ground's ambient alone. It is ambient light, so it works under deferred
// shading too (the sun's translucency remains forward-only).
// A flat leaf card seen edge-on shrinks to a thin, dense streak that reads as a
// stick or blade. _EdgeFade (0 by default) thins a card's alpha as it turns edge-on
// to the camera, using its geometric normal from screen-space derivatives (the
// vertex normals are lighting normals); shadows keep the whole card.
Shader "Mapify/TreeFoliage"
{
    Properties
    {
        _MainTex ("Albedo, alpha cutout", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal map", 2D) = "bump" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.45
        _Wrap ("Light wrap", Range(0, 1)) = 0.4
        _Translucency ("Translucency", Range(0, 1)) = 0.3
        _Occlusion ("Vertex occlusion strength", Range(0, 1)) = 1
        _WindBend ("Wind: branch bend", Range(0, 2)) = 1
        _WindFlutter ("Wind: leaf flutter", Range(0, 2)) = 1
        _Variation ("Instance color variation", Range(0, 1)) = 1
        _AmbientTransmission ("Sky light transmitted from behind a leaf", Range(0, 1)) = 0
        _EdgeFade ("Fade cards seen edge-on", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Cull Off
        CGPROGRAM
        #pragma surface surf TreeLeaf vertex:vert addshadow fullforwardshadows exclude_path:prepass nolightmap nodynlightmap nodirlightmap nometa noforwardadd
        #pragma multi_compile_instancing
        #pragma shader_feature _NORMALMAP
        #pragma target 3.5
        #include "UnityPBSLighting.cginc"

        sampler2D _MainTex;
        sampler2D _BumpMap;
        fixed4 _Color;
        fixed _Cutoff;
        half _Wrap, _Translucency, _Occlusion, _WindBend, _WindFlutter, _Variation, _AmbientTransmission, _EdgeFade;
        float4 _MapifyTreeWind;   // x strength 0-1, y speed, zw world direction (x, z)
        // Beyond the trees' shadow distance nothing shades a crown; dim the sun there
        // like the impostors do: x start, y end distance, z sun share at the end.
        float4 _MapifyTreeSunFade;

        UNITY_INSTANCING_BUFFER_START(TreeProps)
            UNITY_DEFINE_INSTANCED_PROP(float, _TreeVariation)
            UNITY_DEFINE_INSTANCED_PROP(float, _TreeFade)
        UNITY_INSTANCING_BUFFER_END(TreeProps)

        struct Input
        {
            float2 uv_MainTex;
            float4 screenPos;
            float3 worldPos;
            half sunShare;
            fixed4 color : COLOR;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 root = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
            float strength = _MapifyTreeWind.x;
            float bend = v.color.r * _WindBend;
            float flutter = v.color.g * _WindFlutter;
            if (strength > 0 && (bend > 0 || flutter > 0))
            {
                float phase = dot(root.xz, float2(0.071, 0.053));
                float t = _Time.y * _MapifyTreeWind.y;
                if (bend > 0)
                {
                    float sway = (sin(t + phase) * 0.65 + sin(t * 2.31 + phase * 1.7) * 0.35) * strength;
                    float3 direction = mul((float3x3)unity_WorldToObject, float3(_MapifyTreeWind.z, 0, _MapifyTreeWind.w));
                    v.vertex.xyz += direction * (sway * bend * bend * 0.45);
                }
                if (flutter > 0)
                {
                    v.vertex.xyz += v.normal * (sin(t * 6.3 + phase * 13 + (v.vertex.x + v.vertex.z) * 2.7) * 0.05 * flutter * strength);
                }
            }
            float fadeSpan = _MapifyTreeSunFade.y - _MapifyTreeSunFade.x;
            float far = fadeSpan > 0 ? saturate((distance(root, _WorldSpaceCameraPos) - _MapifyTreeSunFade.x) / fadeSpan) : 0;
            o.sunShare = lerp(1, _MapifyTreeSunFade.z, far);
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            // Discard transparent leaf-card pixels before normal/edge-fade/dither work.
            clip(c.a - _Cutoff);
            o.Alpha = c.a;
            #if defined(UNITY_PASS_SHADOWCASTER)
            o.Albedo = c.rgb;
            o.Gloss = 1;
            #else
            if (_EdgeFade > 0)
            {
                // Geometric card normal from screen derivatives; full alpha from about 24 degrees off edge-on.
                float3 geometric = normalize(cross(ddx(IN.worldPos), ddy(IN.worldPos)));
                float facing = abs(dot(geometric, normalize(_WorldSpaceCameraPos - IN.worldPos)));
                o.Alpha *= lerp(1, smoothstep(0.1, 0.4, facing), _EdgeFade);
                clip(o.Alpha - _Cutoff);
            }
            // Cross-fade: p > 0 keeps pixels with dither >= p, p < 0 those below 1 + p.
            float p = UNITY_ACCESS_INSTANCED_PROP(TreeProps, _TreeFade);
            if (p != 0)
            {
                float2 pixel = floor(IN.screenPos.xy / max(IN.screenPos.w, 1e-5) * _ScreenParams.xy);
                float noise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                clip(p > 0 ? noise - p : (1 + p) - noise - 1e-4);
            }
            half variation = UNITY_ACCESS_INSTANCED_PROP(TreeProps, _TreeVariation);
            c.rgb *= 1 + variation * _Variation * half3(0.18, 0.12, 0.04);
            c.rgb *= lerp(1, IN.color.b, _Occlusion);
            o.Albedo = c.rgb;
            o.Gloss = IN.sunShare;   // sun share, read by LightingTreeLeaf
            #ifdef _NORMALMAP
            o.Normal = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
            #endif
            #endif
        }

        // Exact ShadeSH9(n) + k * ShadeSH9(-n) in one SH pass: L0 and L2 are even in n, L1 is odd.
        inline half3 LeafAmbientFast(half3 n, half3 shForward)
        {
            if (_AmbientTransmission <= 0) return shForward;
            #ifdef UNITY_COLORSPACE_GAMMA
            return shForward + _AmbientTransmission * ShadeSH9(half4(-n, 1));
            #else
            half3 l1 = half3(dot(unity_SHAr.xyz, n), dot(unity_SHAg.xyz, n), dot(unity_SHAb.xyz, n));
            half3 shBack = max(0, shForward - 2.0 * l1);
            return shForward + _AmbientTransmission * shBack;
            #endif
        }

        inline half4 LightingTreeLeaf(SurfaceOutput s, half3 viewDir, UnityGI gi)
        {
            half ndl = dot(s.Normal, gi.light.dir);
            half diffuse = saturate(ndl * (1 - _Wrap) + _Wrap);
            half back = saturate(-ndl) * _Translucency * saturate(dot(viewDir, -gi.light.dir) * 0.5 + 0.5);
            half4 c;
            c.rgb = s.Albedo * (gi.light.color * ((diffuse + back) * s.Gloss) + LeafAmbientFast(s.Normal, gi.indirect.diffuse));
            c.a = s.Alpha;
            return c;
        }

        // G-buffer for deferred shading: Lambert (no specular), with the sun share in the
        // diffuse color so only the direct light dims beyond the shadow distance.
        inline half4 LightingTreeLeaf_Deferred(SurfaceOutput s, half3 viewDir, UnityGI gi, out half4 outGBuffer0, out half4 outGBuffer1, out half4 outGBuffer2)
        {
            UnityStandardData data;
            data.diffuseColor = s.Albedo * s.Gloss;
            data.occlusion = 1;
            data.specularColor = 0;
            data.smoothness = 0;
            data.normalWorld = s.Normal;
            UnityStandardDataToGbuffer(data, outGBuffer0, outGBuffer1, outGBuffer2);
            half4 emission = half4(s.Emission, 1);
            #ifdef UNITY_LIGHT_FUNCTION_APPLY_INDIRECT
            emission.rgb += s.Albedo * LeafAmbientFast(s.Normal, gi.indirect.diffuse);
            #endif
            return emission;
        }

        inline void LightingTreeLeaf_GI(SurfaceOutput s, UnityGIInput data, inout UnityGI gi)
        {
            gi = UnityGlobalIllumination(data, 1.0, s.Normal);
        }
        ENDCG
    }
    Fallback Off
}

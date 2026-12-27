// Mapify's tree impostor: one camera-facing quad per terrain tree beyond its
// LOD 1 distance, drawn for a whole terrain tile with DrawMeshInstancedIndirect
// (Mapify.Editor.TreeRenderer). Instances are terrain-local; _TileOrigin is the
// terrain's current position, so floating-origin shifts need no rebuild.
// A prototype may have several views (frames) rendered around the tree, and an
// optional normal atlas (view-space normals) so the sun lights it like the mesh.
// It shares the ambient leaf transmission of Mapify/TreeFoliage (_AmbientTransmission,
// 0 by default).
// The renderer tracks instances near the LOD 1 distance (within its dead zone,
// _ProtoRange.z): the tile's draw hides them, and a second draw (_Tracked = 1) shows
// the tracked ones that are impostors from a per-frame buffer, with the per-instance
// dither of a cross-fade (Mapify/TreeFoliage dithers the mesh on the complementary
// pixels), so a fade ends 0.5 s after an instance changes level.
// A deferred pass writes the G-buffer under deferred shading (Derail Valley's
// non-VR default), so the impostors are in the camera depth texture that the
// game's ambient occlusion, frustum shadows and fog read; a forward-only object
// there gets the shading of whatever lies behind it. A depth-only shadow-caster
// pass puts them in forward cameras' depth texture too.
Shader "Mapify/TreeImpostor"
{
    Properties
    {
        _MainTex ("Impostor atlas", 2D) = "white" {}
        _NormalTex ("Normal atlas (view space, 0-1)", 2D) = "gray" {}
        _HasNormals ("Use the normal atlas", Float) = 0
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.45
        _Lift ("Upward normal share without a normal atlas", Range(0, 1)) = 0.65
        _Wrap ("Light wrap", Range(0, 1)) = 0.4
        _Variation ("Instance color variation", Range(0, 1)) = 1
        _DirectScale ("Sun share (stands in for the self-shadowing of meshes)", Range(0, 1)) = 0.8
        _AmbientTransmission ("Sky light transmitted from behind a leaf", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        CGINCLUDE
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            struct TreeInstance
            {
                float3 position;
                float rotation;
                float width;
                float height;
                float prototype;
                float variation;
                float fade;        // tracked instances: dither parameter (0 all, > 0 keep noise >= p, < 0 keep noise < 1 + p)
            };

            StructuredBuffer<TreeInstance> _Instances;
            float4 _TileOrigin;
            float4 _ProtoRect[32];   // atlas strip: uv x, y, width, height
            float4 _ProtoSize[32];   // quad width, height, bottom at scale 1; frames
            float4 _ProtoRange[32];  // LOD 1 end, cull distance at scale 1; tracked zone beyond the LOD 1 end (fraction)
            float _Tracked;          // 1: this draw shows tracked instances (_Instances from _InstanceOffset)
            float _InstanceOffset;
            sampler2D _MainTex;
            sampler2D _NormalTex;
            half _HasNormals;
            fixed4 _Color;
            fixed _Cutoff;
            half _Lift;
            half _Wrap;
            half _Variation;
            half _DirectScale;
            half _AmbientTransmission;

            // Ambient light on a leaf: the sky around its normal and, through the leaf, behind it.
            // Exact single-pass SH: L0 and L2 are even in n, L1 is odd, so ShadeSH9(-n) = L0 - L1 + L2.
            half3 LeafAmbient(half3 n)
            {
                half3 l0 = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w);
                half3 l1 = half3(dot(unity_SHAr.xyz, n), dot(unity_SHAg.xyz, n), dot(unity_SHAb.xyz, n));
                half3 l2 = SHEvalLinearL2(half4(n, 1));
                half3 even = l0 + l2;
                half3 front = max(0, even + l1);
                if (_AmbientTransmission > 0)
                {
                    half3 back = max(0, even - l1);
                    front += _AmbientTransmission * back;
                }
                #ifdef UNITY_COLORSPACE_GAMMA
                front = LinearToGammaSpace(front);
                #endif
                return front;
            }

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 side : TEXCOORD1;
                half3 facing : TEXCOORD2;
                half4 tint : TEXCOORD3;      // rgb tint, a dither parameter
                float4 screen : TEXCOORD4;
                UNITY_FOG_COORDS(5)
            };

            // Same mapping as Mapify/TreeFoliage: v in [-1, 1).
            half3 Variation(half v)
            {
                return 1 + v * _Variation * half3(0.18, 0.12, 0.04);
            }

            v2f vert(appdata v, uint id : SV_InstanceID)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                TreeInstance t = _Instances[id + (uint)_InstanceOffset];
                uint p = (uint)t.prototype;
                float3 root = _TileOrigin.xyz + t.position;
                float3 toEye = _WorldSpaceCameraPos - root;
                float distSq = dot(toEye, toEye);
                float4 range = _ProtoRange[p];
                // The tile's draw leaves the tracked zone to the tracked draw (with a sliver
                // of overlap, where both draw the same full impostor, so none goes missing).
                float tracked = range.x * t.height * (1 + range.z) * 0.9999;
                float maxDist = range.y * t.height;
                if ((_Tracked < 0.5 && distSq < tracked * tracked) || distSq > maxDist * maxDist)
                {
                    o.pos = float4(0, 0, -2, 1);   // outside the clip volume: the quad is culled
                    return o;
                }
                float4 size = _ProtoSize[p];
                // View-space Z is negative in front of the camera; cull quads well behind the near plane
                // before computing atan2/fmod and billboard axes.
                float viewForwardDist = dot(toEye, UNITY_MATRIX_V[2].xyz);
                if (viewForwardDist < -(size.x * t.width + size.y * t.height + 8.0))
                {
                    o.pos = float4(0, 0, -2, 1);
                    return o;
                }
                float2 flat = toEye.xz;
                float flatLength = max(length(flat), 1e-3);
                float3 facing = float3(flat.x / flatLength, 0, flat.y / flatLength);
                float3 side = float3(-facing.z, 0, facing.x);   // camera right
                float3 world = root + side * (v.vertex.x * size.x * t.width)
                             + float3(0, (size.z + v.vertex.y * size.y) * t.height, 0);
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                // The view rendered closest to this camera direction, in the tree's frame.
                float frames = max(size.w, 1);
                float azimuth = atan2(toEye.x, toEye.z) - t.rotation;
                float frame = fmod(round(azimuth / (6.2831853 / frames)), frames);
                frame = frame < 0 ? frame + frames : frame;
                float4 rect = _ProtoRect[p];
                float cell = rect.z / frames;
                o.uv = float2(rect.x + (frame + v.uv.x) * cell, rect.y + v.uv.y * rect.w);
                o.side = side;
                o.facing = facing;
                o.tint = half4(Variation(t.variation), _Tracked > 0.5 ? t.fade : 0);
                o.screen = ComputeScreenPos(o.pos);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // Albedo (tinted), world normal and the dither, shared by both passes.
            half3 Surface(v2f i, out half3 n)
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                clip(c.a - _Cutoff);
                // Cross-fade dither (same noise as Mapify/TreeFoliage); the mesh keeps the
                // complementary pixels.
                float p = i.tint.a;
                if (p != 0)
                {
                    float2 pixel = floor(i.screen.xy / i.screen.w * _ScreenParams.xy);
                    float noise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                    clip(p > 0 ? noise - p : (1 + p) - noise - 1e-4);
                }
                if (_HasNormals > 0.5)
                {
                    half3 v = tex2D(_NormalTex, i.uv).xyz * 2 - 1;   // x right, y up, z toward the camera
                    n = normalize(v.x * i.side + v.y * half3(0, 1, 0) + v.z * i.facing);
                }
                else
                {
                    n = normalize(i.facing * (1 - _Lift) + half3(0, _Lift, 0));
                }
                return c.rgb * i.tint.rgb;
            }
        ENDCG

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_fog

            fixed4 frag(v2f i) : SV_Target
            {
                half3 n;
                half3 albedo = Surface(i, n);
                half ndl = dot(n, _WorldSpaceLightPos0.xyz);
                half diffuse = saturate(ndl * (1 - _Wrap) + _Wrap);
                half3 light = _LightColor0.rgb * (diffuse * _DirectScale) + LeafAmbient(n);
                fixed4 col = fixed4(albedo * light, 1);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // G-buffer for deferred shading: Lambert (no specular), the sun share in the
        // diffuse color, ambient light in the emission target.
        Pass
        {
            Tags { "LightMode" = "Deferred" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDeferred
            #pragma target 4.5
            #pragma exclude_renderers nomrt
            #pragma multi_compile ___ UNITY_HDR_ON

            void fragDeferred(v2f i, out half4 outGBuffer0 : SV_Target0, out half4 outGBuffer1 : SV_Target1,
                              out half4 outGBuffer2 : SV_Target2, out half4 outEmission : SV_Target3)
            {
                half3 n;
                half3 albedo = Surface(i, n);
                outGBuffer0 = half4(albedo * _DirectScale, 1);   // diffuse, occlusion
                outGBuffer1 = half4(0, 0, 0, 0);                  // specular, smoothness
                outGBuffer2 = half4(n * 0.5 + 0.5, 1);
                half3 ambient = albedo * LeafAmbient(n);
                #ifndef UNITY_HDR_ON
                ambient = exp2(-ambient);
                #endif
                outEmission = half4(ambient, 1);
            }
            ENDCG
        }

        // Depth only, for the camera depth texture of forward cameras (the renderer
        // draws impostors with shadow casting off, so this pass casts no shadows).
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            #pragma target 4.5

            fixed4 fragDepth(v2f i) : SV_Target
            {
                fixed alpha = tex2D(_MainTex, i.uv).a * _Color.a;
                clip(alpha - _Cutoff);
                float p = i.tint.a;
                if (p != 0)
                {
                    float2 pixel = floor(i.screen.xy / i.screen.w * _ScreenParams.xy);
                    float noise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
                    clip(p > 0 ? noise - p : (1 + p) - noise - 1e-4);
                }
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}

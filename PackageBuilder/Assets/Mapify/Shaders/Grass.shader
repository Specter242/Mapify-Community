// Mapify's terrain grass and wildflower shader (Mapify.Editor.GrassRenderer). Each
// cell's plants are one compute buffer drawn with DrawMeshInstancedIndirect, one call
// per prototype from _InstanceOffset; instances are terrain-local and _TileOrigin is
// the terrain's current position, so floating-origin shifts need no rebuild.
// Per instance: rotation about Y, height and width scale, a color variation, and a
// key that sets where in the distance falloff (_GrassRange: draw distance, falloff
// start as a fraction, fade length, density) the plant thins out and whether it
// is kept at reduced density (Mapify.Core.GrassPlacement.Visible computes the same).
// Distance changes sample coverage only. Roots and silhouettes stay at full scale.
// Mesh vertex colors: red = bend weight (0 at the root, 1 at the tip), green = flutter,
// blue = ambient occlusion. Lighting normals lean toward up (_UpNormal), so plants
// shade like the ground they grow from. Wind sways tips with the global
// _MapifyGrassWind (strength, speed, direction x, z) in gusts that travel across a
// field. A slow tile-local patch noise shifts some areas toward _DryColor.
// A deferred pass writes the G-buffer (Derail Valley's non-VR default), so the plants
// are in the camera depth texture its ambient occlusion, frustum shadows and fog read;
// a forward pass with wrapped light and translucency serves VR and forward cameras,
// and a depth-only shadow-caster pass puts them in forward cameras' depth texture.
// The renderer draws with shadow casting off, as Derail Valley's own grass.
Shader "Mapify/Grass"
{
    Properties
    {
        // Set by GrassRenderer from GrassPrototype.texture; the prefab's material leaves it empty (see
        // GrassPrototype). Without one the default black has zero alpha, so nothing is drawn.
        _MainTex ("Albedo, alpha cutout", 2D) = "black" {}
        [Toggle] _CardAtlas ("Four card variants (2x2)", Float) = 0
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.4
        _Wrap ("Light wrap (forward)", Range(0, 1)) = 0.35
        _Translucency ("Translucency (forward)", Range(0, 1)) = 0.3
        _UpNormal ("Lighting normal toward up", Range(0, 1)) = 0.6
        _Occlusion ("Vertex occlusion strength", Range(0, 1)) = 1
        _WindBend ("Wind: bend", Range(0, 2)) = 1
        _WindFlutter ("Wind: flutter", Range(0, 2)) = 1
        _Variation ("Instance color variation", Range(0, 2)) = 1
        _DryColor ("Dry patch tint", Color) = (1.12, 1.0, 0.72, 1)
        _DryAmount ("Dry patch strength", Range(0, 1)) = 0.5
        _PatchScale ("Patch size (m)", Float) = 18
        _AmbientTransmission ("Sky light transmitted from behind a blade", Range(0, 1)) = 0.3
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        CGINCLUDE
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            struct GrassInstance
            {
                float3 position;
                float rotation;
                float height;
                float width;
                float variation;
                float key;
            };

            StructuredBuffer<GrassInstance> _Instances;
            float4 _TileOrigin;
            float _InstanceOffset;
            float4 _GrassRange;        // x draw distance, y falloff start (fraction), z fade length, w density
            float4 _MapifyGrassWind;   // x strength 0-1, y speed, zw world direction (x, z)
            sampler2D _MainTex;
            fixed4 _Color;
            fixed _Cutoff;
            float _CardAtlas;
            half _Wrap, _Translucency, _UpNormal, _Occlusion, _WindBend, _WindFlutter, _Variation;
            half4 _DryColor;
            half _DryAmount;
            float _PatchScale;
            half _AmbientTransmission;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tint : TEXCOORD2;     // rgb tint, a occlusion
                float3 world : TEXCOORD3;
                half3 ambient : TEXCOORD4;  // per-vertex BladeAmbient(o.normal)
                UNITY_FOG_COORDS(5)
                float2 fade : TEXCOORD6;    // coverage and stable per-plant dither phase
            };

            // Value noise in [0, 1] from an ALU-only lattice hash (no texture or sin() needed).
            float Hash2(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise2(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float a = Hash2(i), b = Hash2(i + float2(1, 0)), c = Hash2(i + float2(0, 1)), d = Hash2(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Same as Mapify.Core.GrassPlacement.Visible.
            float Visible(float distance, float key)
            {
                float start = saturate(_GrassRange.y);
                float end = _GrassRange.x * (start + (1 - start) * (1 - saturate(key)));
                return _GrassRange.z > 0 ? saturate((end - distance) / _GrassRange.z) : (distance < end ? 1 : 0);
            }

            v2f vert(appdata v, uint id : SV_InstanceID)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                GrassInstance g = _Instances[id + (uint)_InstanceOffset];
                // Reduced density keeps the plants whose second key is below it.
                if (frac(g.key * 13.37 + 0.31) >= _GrassRange.w)
                {
                    o.pos = float4(0, 0, -2, 1);
                    return o;
                }
                float3 root = _TileOrigin.xyz + g.position;
                float3 toEye = _WorldSpaceCameraPos - root;
                float distSq = dot(toEye, toEye);
                if (distSq >= _GrassRange.x * _GrassRange.x)
                {
                    o.pos = float4(0, 0, -2, 1);
                    return o;
                }
                float visible = Visible(sqrt(distSq), g.key);
                if (visible <= 0)
                {
                    o.pos = float4(0, 0, -2, 1);   // outside the clip volume: the plant is culled
                    return o;
                }
                float s, c;
                sincos(g.rotation, s, c);
                float patch = Noise2(g.position.xz / max(_PatchScale, 1)) * 0.65 + Noise2(g.position.xz / max(_PatchScale * 0.31, 1)) * 0.35;
                // Dry areas grow shorter. Skew the silhouette independently of the
                // fade key so plants do not all form the same upright fan.
                float dry = saturate((patch - 0.35) * 2.5) * _DryAmount;
                float3 p = v.vertex.xyz * float3(g.width, g.height, g.width);
                p.y *= 1 - 0.65 * dry;
                p.x += p.y * (0.32 * g.variation);
                float2 uv = v.uv;
                if (_CardAtlas > 0.5)
                {
                    // Alpha encodes the card index in thirds. Independent hashes
                    // keep repeats on neighboring cards from lining up, even for
                    // plants with similar height, tint or distance falloff.
                    float card = round(v.color.a * 3);
                    float pick = Hash2(float2(g.rotation, card + 1));
                    float variant = floor(4 * pick);
                    float2 quadrant = float2(fmod(variant, 2), floor(variant * 0.5));
                    uv.x = frac(pick * 4) < 0.5 ? uv.x : 1 - uv.x;
                    uv = (quadrant + uv) * 0.5;
                    p.y *= 0.76 + 0.24 * frac(pick * 13);
                    p.z += p.y * (frac(pick * 37) - 0.5) * 0.55;
                }
                else if (g.rotation > 3.141593) uv.x = 1 - uv.x;
                float3 offset = float3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
                float3 n = float3(c * v.normal.x + s * v.normal.z, v.normal.y, -s * v.normal.x + c * v.normal.z);

                // Tile-local coordinates keep tint and wind phase fixed through origin shifts.
                float strength = _MapifyGrassWind.x;
                if (strength > 0 && (v.color.r > 0 || v.color.g > 0))
                {
                    float2 direction = _MapifyGrassWind.zw;
                    float t = _Time.y * _MapifyGrassWind.y;
                    // Gusts roll across the field along the wind; each plant also sways on its own.
                    float gust = sin(dot(g.position.xz, direction) * 0.12 - t * 1.6) * 0.5 + 0.5;
                    float phase = dot(g.position.xz, float2(0.37, 0.23)) + g.key * 6.2831;
                    float sway = (0.35 + 0.65 * gust) * (sin(t * 1.9 + phase) * 0.6 + sin(t * 3.7 + phase * 1.3) * 0.4) * strength;
                    float bend = v.color.r * v.color.r * _WindBend;
                    float lean = (0.25 + 0.75 * gust) * strength * 0.5;
                    float reach = max(p.y, 0.05) * 0.35;
                    offset.xz += direction * (bend * reach * (lean + sway));
                    offset.y -= bend * reach * (lean * lean) * 0.5;
                    offset.xz += float2(-direction.y, direction.x) * (sin(t * 7.1 + phase * 3.1) * 0.03 * v.color.g * _WindFlutter * strength);
                }
                float3 world = root + offset;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.world = world;
                o.uv = uv;
                o.fade = float2(visible, frac(g.key * 71.23));
                half3 wn = normalize(lerp(n, float3(0, 1, 0), _UpNormal));
                o.normal = wn;
                half3 l0 = half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w);
                half3 l1 = half3(dot(unity_SHAr.xyz, wn), dot(unity_SHAg.xyz, wn), dot(unity_SHAb.xyz, wn));
                half3 l2 = SHEvalLinearL2(half4(wn, 1));
                half3 shEven = l0 + l2;
                half3 amb = max(0, shEven + l1);
                if (_AmbientTransmission > 0) amb += _AmbientTransmission * max(0, shEven - l1);
                #ifdef UNITY_COLORSPACE_GAMMA
                amb = LinearToGammaSpace(amb);
                #endif
                o.ambient = amb;
                half3 tint = 1 + g.variation * _Variation * half3(0.12, 0.10, 0.05);
                tint *= lerp(half3(1, 1, 1), _DryColor.rgb, dry);
                o.tint = half4(tint, lerp(1, v.color.b, _Occlusion));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half3 Albedo(v2f i)
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                clip(c.a - _Cutoff);
                // Interleaved gradient noise. The phase separates overlapping plants.
                // Use the same pixel mask for forward, deferred and depth, without
                // alpha blending, sorting or a time-dependent random seed.
                if (i.fade.x < 1)
                {
                    float threshold = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715))) + i.fade.y);
                    clip(i.fade.x - threshold);
                }
                return c.rgb * i.tint.rgb * i.tint.a;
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
                half3 albedo = Albedo(i);
                half3 n = normalize(i.normal);
                half3 view = normalize(_WorldSpaceCameraPos - i.world);
                half ndl = dot(n, _WorldSpaceLightPos0.xyz);
                half diffuse = saturate(ndl * (1 - _Wrap) + _Wrap);
                half back = _Translucency * saturate(dot(view, -_WorldSpaceLightPos0.xyz));
                fixed4 col = fixed4(albedo * (_LightColor0.rgb * (diffuse + back) + i.ambient), 1);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }

        // G-buffer for deferred shading: Lambert (no specular), ambient light in the
        // emission target.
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
                half3 albedo = Albedo(i);
                half3 n = normalize(i.normal);
                outGBuffer0 = half4(albedo, 1);          // diffuse, occlusion
                outGBuffer1 = half4(0, 0, 0, 0);         // specular, smoothness
                outGBuffer2 = half4(n * 0.5 + 0.5, 1);
                half3 ambient = albedo * i.ambient;
                #ifndef UNITY_HDR_ON
                ambient = exp2(-ambient);
                #endif
                outEmission = half4(ambient, 1);
            }
            ENDCG
        }

        // Depth only, for the camera depth texture of forward cameras (the renderer
        // draws with shadow casting off, so this pass casts no shadows).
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
                Albedo(i);
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}

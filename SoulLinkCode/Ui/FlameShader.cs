using Godot;

namespace SoulLink.SoulLinkCode.Ui;

/// <summary>
/// A canvas shader for Necrobinder-pink flames rising from the edge of a rounded box: around the Embark button, and as
/// the little flame on the Soul Link toggle. It draws added light, so it glows over whatever is behind it.
/// </summary>
internal static class FlameShader
{
    private static Shader? _shader;

    /// <summary>Necrobinder's colors, from her map drawing, targeting line and energy outline.</summary>
    public static readonly Color Magenta = Color.FromHtml("AC0486");

    public static readonly Color Pink = Color.FromHtml("FD98C9");

    public static readonly Color DeepPurple = Color.FromHtml("702D6F");

    public static readonly Color Core = Color.FromHtml("FFE6F2");

    /// <summary>A material for one flame, with its own shape. Everything else is shared.</summary>
    /// <param name="shape">How the flame is shaped.</param>
    public static ShaderMaterial Create(FlameShape shape)
    {
        var material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
        material.SetShaderParameter("corner", shape.Corner);
        material.SetShaderParameter("top_reach", shape.TopReach);
        material.SetShaderParameter("side_reach", shape.SideReach);
        material.SetShaderParameter("bottom_reach", shape.BottomReach);
        material.SetShaderParameter("taper", shape.Taper);
        material.SetShaderParameter("noise_px", shape.NoisePx);
        material.SetShaderParameter("speed", shape.Speed);
        material.SetShaderParameter("halo_px", shape.HaloPx);
        material.SetShaderParameter("embers", shape.Embers);
        material.SetShaderParameter("ember_px", shape.EmberPx);
        material.SetShaderParameter("edge_px", shape.EdgePx);
        material.SetShaderParameter("wick", shape.Wick);
        material.SetShaderParameter("rooted", shape.Rooted);
        material.SetShaderParameter("ragged", shape.Ragged);
        material.SetShaderParameter("hollow", shape.Hollow ? 1f : 0f);
        material.SetShaderParameter("core_color", Core);
        material.SetShaderParameter("mid_color", Pink);
        material.SetShaderParameter("outer_color", Magenta);
        material.SetShaderParameter("strength", 0f);
        material.SetShaderParameter("visibility", 1f);
        return material;
    }

    /// <summary>Sets one of a flame's values, if it has the flame material.</summary>
    public static void Set(CanvasItem? flame, string name, Variant value)
    {
        if (flame is not null && GodotObject.IsInstanceValid(flame) && flame.Material is ShaderMaterial material)
        {
            material.SetShaderParameter(name, value);
        }
    }

    /// <summary>How lit a flame is: 0 out, 1 lit, above 1 flaring.</summary>
    public static float StrengthOf(CanvasItem? flame) =>
        flame is not null && GodotObject.IsInstanceValid(flame) && flame.Material is ShaderMaterial material
            ? material.GetShaderParameter("strength").AsSingle()
            : 0f;

    // Distances are in the node's own pixels. The box is where the flames start; nothing is drawn inside it, and the node
    // is drawn behind its parent, so the button covers the flames' roots.
    private const string Code = """
        shader_type canvas_item;
        render_mode blend_add, unshaded;

        uniform vec4 button_rect = vec4(0.0, 0.0, 100.0, 40.0);
        uniform vec2 rect_size = vec2(100.0, 100.0);
        uniform float corner = 16.0;
        uniform float strength = 0.0;
        uniform float visibility = 1.0;
        uniform float top_reach = 90.0;
        uniform float side_reach = 30.0;
        uniform float bottom_reach = 12.0;
        uniform float taper = 1.5;
        uniform float noise_px = 36.0;
        uniform float speed = 1.4;
        uniform float halo_px = 16.0;
        uniform float embers = 1.0;
        uniform float ember_px = 24.0;
        uniform float edge_px = 16.0;
        uniform float wick = 0.0;
        uniform float rooted = 0.55;
        uniform float ragged = 0.24;
        uniform float hollow = 1.0;
        uniform sampler2D shape : filter_linear, repeat_disable;
        uniform float use_shape = 0.0;
        uniform float shape_range = 128.0;
        uniform vec4 core_color : source_color = vec4(1.0, 0.902, 0.949, 1.0);
        uniform vec4 mid_color : source_color = vec4(0.992, 0.596, 0.788, 1.0);
        uniform vec4 outer_color : source_color = vec4(0.675, 0.016, 0.525, 1.0);

        varying vec2 px;

        void vertex() {
            px = VERTEX;
        }

        float hash(vec2 p) {
            ivec2 ip = ivec2(floor(p)) + ivec2(65536);
            uint h = uint(ip.x) * 1597334677u ^ uint(ip.y) * 3812015801u;
            h = (h ^ (h >> 16u)) * 2246822519u;
            h = h ^ (h >> 13u);
            return float(h) / 4294967295.0;
        }

        float value_noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            float a = hash(i);
            float b = hash(i + vec2(1.0, 0.0));
            float c = hash(i + vec2(0.0, 1.0));
            float d = hash(i + vec2(1.0, 1.0));
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }

        float fbm(vec2 p) {
            vec2 q = p;
            float value = 0.0;
            float amplitude = 0.5;
            for (int i = 0; i < 4; i++) {
                value += amplitude * value_noise(q);
                q = q * 2.03 + vec2(17.0, 9.0);
                amplitude *= 0.5;
            }
            return value;
        }

        float rounded_box(vec2 p, vec2 c, vec2 h, float r) {
            vec2 q = abs(p - c) - h + vec2(r);
            return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
        }

        void fragment() {
            // How far this pixel is from the edge the flames rise from, and the way out from it.
            float d;
            vec2 dir = vec2(0.0, -1.0);
            if (use_shape > 0.5) {
                // The button art's own outline, read from its pictures.
                vec3 s = texture(shape, px / rect_size).rgb;
                d = (s.r - 0.5) * 2.0 * shape_range;
                vec2 g = s.gb * 2.0 - 1.0;
                if (length(g) > 0.001) {
                    dir = normalize(g);
                }
            } else {
                vec2 half_size = max(button_rect.zw * 0.5, vec2(1.0));
                vec2 centre = button_rect.xy + half_size;
                float r = clamp(corner, 0.0, min(half_size.x, half_size.y));
                d = rounded_box(px, centre, half_size, r);
                vec2 rel = px - centre;
                vec2 q = max(abs(rel) - half_size + vec2(r), vec2(0.0));
                if (q.x + q.y > 0.0) {
                    dir = normalize(q) * sign(rel);
                }
            }
            float out_d = max(d, 0.0);

            // How much the nearest edge faces up: 1 straight up, 0 sideways, -1 down.
            float up = -dir.y;

            float lift = up >= 0.0 ? mix(side_reach, top_reach, pow(up, taper)) : mix(side_reach, bottom_reach, -up);
            float grow = clamp(strength, 0.0, 2.0);
            float reach = lift * grow;

            // Tongues: a flicker pattern stretched upward and rising. It's read part of the way back towards the edge, so
            // a tongue keeps its length as it rises instead of breaking up into blobs.
            vec2 base_px = px - dir * out_d * rooted;
            vec2 nq = vec2(base_px.x, base_px.y * 0.55) / noise_px + vec2(0.0, TIME * speed);
            float warp = fbm(nq * 1.7 + vec2(TIME * 0.31, 0.0));
            float n = smoothstep(0.21, 0.71, fbm(nq + vec2(warp * 0.85, 0.0)));
            float tongue = reach * mix(ragged, 1.0, pow(n, 1.8));
            float heat = 1.0 - out_d / max(tongue, 0.001);

            // Hottest on top; the sides and bottom keep the glow but less of the white heart.
            float topness = mix(0.55, 1.0, max(up, 0.0));
            float outer = smoothstep(0.0, 0.22, heat);
            float body = smoothstep(0.22, 0.55, heat) * topness;
            float core = smoothstep(0.55, 0.92, heat) * smoothstep(0.25, 0.75, n) * topness;
            vec3 col = outer_color.rgb * outer * 0.9 + mid_color.rgb * body * 0.55 + core_color.rgb * core * 0.45;
            col += outer_color.rgb * exp(-out_d / max(halo_px * (0.6 + 0.4 * max(up, 0.0)), 0.001)) * 0.35;

            // Embers drifting up out of the flames.
            vec2 eg = vec2(px.x / ember_px, px.y / ember_px + TIME * speed * 1.7);
            vec2 cell = floor(eg);
            float pick = hash(cell);
            vec2 spot = vec2(hash(cell + vec2(17.0, 5.0)), hash(cell + vec2(3.0, 29.0))) * 0.6 + vec2(0.2);
            float ember = (1.0 - smoothstep(0.0, 0.13, length(fract(eg) - spot))) * step(0.86, pick);
            float zone = out_d / max(reach, 0.001);
            ember *= smoothstep(0.15, 0.45, zone) * (1.0 - smoothstep(0.75, 1.05, zone)) * smoothstep(0.1, 0.5, up);
            ember *= 0.55 + 0.45 * sin(TIME * 8.0 + pick * 60.0);
            col += core_color.rgb * ember * embers;

            float lit = smoothstep(0.0, 0.35, grow) * (1.0 + max(grow - 1.0, 0.0));
            col *= lit * mix(1.0, smoothstep(-2.0, 1.0, d), hollow);

            // While the flame is out, a dim glow where it would be, like a wick.
            col += outer_color.rgb * wick * (1.0 - smoothstep(0.0, 0.6, grow)) * exp(-out_d / 3.0) * 0.6;

            vec2 to_edge = min(px, rect_size - px);
            col *= smoothstep(0.0, max(edge_px, 0.001), min(to_edge.x, to_edge.y));
            COLOR = vec4(col * visibility, 1.0);
        }
        """;
}

/// <summary>How a flame is shaped, in pixels.</summary>
/// <param name="Corner">The box's corner radius.</param>
/// <param name="TopReach">How high the flames rise above the box at full strength.</param>
/// <param name="SideReach">How far they reach out of the sides.</param>
/// <param name="BottomReach">How far they reach below.</param>
/// <param name="Taper">How sharply they shorten from the top towards the sides.</param>
/// <param name="NoisePx">How big the flicker pattern is.</param>
/// <param name="Speed">How fast it rises.</param>
/// <param name="HaloPx">How far the soft glow around the box spreads.</param>
/// <param name="Embers">How bright the drifting embers are; 0 for none.</param>
/// <param name="EmberPx">How far apart they are.</param>
/// <param name="EdgePx">How far from the node's edge the flames fade out, so nothing is cut off.</param>
/// <param name="Wick">How bright the glow is while the flame is out; 0 for none.</param>
/// <param name="Rooted">How far back towards the edge a tongue's length is decided: more makes steadier tongues.</param>
/// <param name="Ragged">How short the shortest tongues are, as a share of the longest: less makes a more ragged edge.</param>
/// <param name="Hollow">Whether to leave the box itself dark, for a box the button covers.</param>
internal sealed record FlameShape(
    float Corner,
    float TopReach,
    float SideReach,
    float BottomReach,
    float Taper,
    float NoisePx,
    float Speed,
    float HaloPx,
    float Embers,
    float EmberPx,
    float EdgePx,
    float Wick,
    float Rooted,
    float Ragged,
    bool Hollow);

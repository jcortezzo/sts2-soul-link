using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using SoulLink.SoulLinkCode.Lobby;

namespace SoulLink.SoulLinkCode.Ui;

/// <summary>
/// The Soul Link toggle above a co-op lobby's Embark button, and Necrobinder-pink flames around the button while Soul
/// Link is on, tracing the button's art. The host clicks the toggle to link the run or not: the flames light with a
/// burst and a whoosh, or go out in a puff of smoke. Clients see and hear the host's choice but can't change it. Both
/// are children of the button, so they slide with it, and they fade out while the button is hidden, as after clicking
/// Embark.
/// </summary>
internal static class LobbyToggle
{
    private const string BadgeName = "SoulLinkToggle";
    private const string RingName = "SoulLinkFlames";
    private const string IconName = "Flame";
    private const string PanelName = "Panel";
    private const string LabelName = "Label";

    private const string LitMeta = "soul_link_lit";
    private const string ShownMeta = "soul_link_shown";
    private const string PressedMeta = "soul_link_pressed";
    private const string HookedMeta = "soul_link_hooked";
    private const string FlameTweenMeta = "soul_link_flame_tween";
    private const string FadeTweenMeta = "soul_link_fade_tween";
    private const string ScaleTweenMeta = "soul_link_scale_tween";
    private const string ShakeTweenMeta = "soul_link_shake_tween";
    private const string PlaceMeta = "soul_link_place";
    private const string ArtMeta = "soul_link_art";
    private const string ArtSizeMeta = "soul_link_art_size";

    private const string FontPath = "res://themes/kreon_bold_shared.tres";
    /// <summary>The fire whoosh the game plays for kindling a campfire, with the click of a tickbox being ticked.</summary>
    private const string IgniteSound = "event:/sfx/characters/attack_fire";

    private const string TickSound = "event:/sfx/ui/clicks/ui_checkbox_on";
    private const string SnuffSound = "event:/sfx/ui/clicks/ui_checkbox_off";
    private const string HoverSound = "event:/sfx/ui/clicks/ui_hover";

    /// <summary>How far the flames flare up past fully lit as they light.</summary>
    private const float Flare = 1.35f;

    /// <summary>The game's fire bursts are 0.75 for a creature; the button is smaller.</summary>
    private const float BurstScale = 0.6f;

    /// <summary>
    /// The space between the top of the button's art and the toggle above it: the flames rise into it, and their tips
    /// reach the toggle as they flare.
    /// </summary>
    private const float BadgeGap = 52;

    /// <summary>How far the flame node reaches past the button's art, with room for the flames and their fade.</summary>
    private const float RingSide = 68;

    private const float RingTop = 100;
    private const float RingBottom = 36;

    /// <summary>
    /// When the art's outline can't be read, how far inside the art's rectangle the flames start, as the art rarely
    /// fills it to the edge.
    /// </summary>
    private const float RingInset = 4;

    private static readonly Vector2 BadgeSize = new(196, 58);

    /// <summary>The toggle's own little flame, rising above the toggle from a wick near its left end.</summary>
    private static readonly Vector2 IconSize = new(44, 84);

    private static readonly Rect2 Wick = new(18, 62, 8, 4);
    private static readonly Vector2 WickOnBadge = new(34, 40);

    private static readonly FlameShape RingShape = new(
        Corner: 16, TopReach: 60, SideReach: 30, BottomReach: 12, Taper: 1.5f, NoisePx: 36, Speed: 1.4f,
        HaloPx: 16, Embers: 1, EmberPx: 24, EdgePx: 16, Wick: 0, Rooted: 0.55f, Ragged: 0.24f, Hollow: true);

    private static readonly FlameShape IconShape = new(
        Corner: 2, TopReach: 40, SideReach: 8, BottomReach: 3, Taper: 2.5f, NoisePx: 9, Speed: 2f,
        HaloPx: 5, Embers: 0, EmberPx: 8, EdgePx: 3, Wick: 1, Rooted: 0.5f, Ragged: 0.6f, Hollow: false);

    private static readonly Color Cream = Color.FromHtml("FFF6E2");
    private static readonly Color Ash = Color.FromHtml("9A909E");
    private static readonly Color AshBorder = Color.FromHtml("554C59");
    private static readonly Color Soot = Color.FromHtml("1C161E");

    /// <summary>The buttons with a toggle, by instance id, so a change from the host reaches whichever screen is open.</summary>
    private static readonly List<ulong> Buttons = [];

    /// <summary>Whether the log already says how the flames were fitted to the button, which it says once a game.</summary>
    private static bool _shapeLogged;

    /// <summary>Adds the toggle and flames to a lobby's Embark button, or updates them, showing the current choice.</summary>
    public static void Attach(NConfirmButton button)
    {
        if (!GodotObject.IsInstanceValid(button))
        {
            return;
        }

        if (button.ClipContents)
        {
            MainFile.Logger.Warn("The Embark button clips its contents, so the Soul Link toggle and flames may not show.");
        }

        if (button.GetNodeOrNull<ColorRect>(RingName) is null)
        {
            AddRing(button);
        }

        if (button.GetNodeOrNull<Control>(BadgeName) is null)
        {
            AddBadge(button);
        }

        if (!button.HasMeta(HookedMeta) && button.GetNodeOrNull<Control>("Image") is { } image)
        {
            button.SetMeta(HookedMeta, true);
            image.ItemRectChanged += () => Guard.Run("place the Soul Link toggle", () => Layout(button));
        }

        Layout(button, force: true);
        var id = button.GetInstanceId();
        if (!Buttons.Contains(id))
        {
            Buttons.Add(id);
        }

        Apply(button, animate: false);
        Show(button, button.IsEnabled, instantly: true);
    }

    /// <summary>Takes the toggle and flames off a button, as when its screen opens for a single-player run.</summary>
    public static void Detach(NConfirmButton? button)
    {
        if (button is null || !GodotObject.IsInstanceValid(button))
        {
            return;
        }

        Buttons.Remove(button.GetInstanceId());
        if (button.GetNodeOrNull<Control>(BadgeName) is { } badge)
        {
            NHoverTipSet.Remove(badge);
        }

        // Taken off at once, so a toggle added again right away gets the same names.
        foreach (var name in new[] { BadgeName, RingName })
        {
            if (button.GetNodeOrNull<Node>(name) is { } node)
            {
                button.RemoveChild(node);
                node.QueueFree();
            }
        }
    }

    /// <summary>Shows a new choice on every toggle, lighting or putting out the flames if asked.</summary>
    public static void Refresh(bool animate)
    {
        foreach (var id in Buttons.ToList())
        {
            if (GodotObject.InstanceFromId(id) is NConfirmButton button && GodotObject.IsInstanceValid(button))
            {
                Guard.Run("show the Soul Link choice", () => Apply(button, animate));
            }
            else
            {
                Buttons.Remove(id);
            }
        }
    }

    /// <summary>Fades the toggle and flames with the button when it's enabled or disabled, which slides it in or out.</summary>
    public static void Follow(NConfirmButton button)
    {
        if (button.GetNodeOrNull<Control>(BadgeName) is not null)
        {
            Show(button, button.IsEnabled, instantly: false);
        }
    }

    private static void AddRing(NConfirmButton button)
    {
        var ring = new ColorRect
        {
            Name = RingName,
            Color = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            ShowBehindParent = true,
            Material = FlameShader.Create(RingShape),
        };

        // First and behind the button, so the button's art covers the flames' roots and its hover outline draws on top.
        button.AddChild(ring);
        button.MoveChild(ring, 0);
    }

    private static void AddBadge(NConfirmButton button)
    {
        var badge = new Control
        {
            Name = BadgeName,
            Size = BadgeSize,
            CustomMinimumSize = BadgeSize,
            PivotOffset = BadgeSize / 2,
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.None,
        };

        var box = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.035f, 0.08f, 0.9f),
            BorderColor = AshBorder,
            ShadowColor = new Color(0f, 0f, 0f, 0.45f),
            ShadowSize = 8,
            AntiAliasing = true,
            CornerDetail = 12,
        };
        box.SetBorderWidthAll(3);
        box.SetCornerRadiusAll((int)(BadgeSize.Y / 2));
        var panel = new Panel { Name = PanelName, Size = BadgeSize, MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", box);
        badge.AddChild(panel);

        badge.AddChild(new ColorRect
        {
            Name = IconName,
            Color = Colors.White,
            Position = WickOnBadge - new Vector2(Wick.Position.X + Wick.Size.X / 2, Wick.End.Y),
            Size = IconSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = IconMaterial(),
        });

        var label = new Label
        {
            Name = LabelName,
            Text = "Soul Link",
            Position = new Vector2(60, 0),
            Size = new Vector2(BadgeSize.X - 60 - 12, BadgeSize.Y),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.Off,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        try
        {
            if (PreloadManager.Cache.GetAsset<Font>(FontPath) is { } font)
            {
                label.AddThemeFontOverride("font", font);
            }
        }
        catch (Exception ex)
        {
            // The game's own font only makes it match; the theme's font still reads.
            MainFile.Logger.Warn($"Soul Link couldn't load the game's font for its toggle: {ex.Message}");
        }

        label.AddThemeFontSizeOverride("font_size", 24);
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeConstantOverride("shadow_offset_x", 2);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.25f));
        badge.AddChild(label);

        badge.MouseEntered += () => Guard.Run("hover the Soul Link toggle", () => Hovered(badge, true));
        badge.MouseExited += () => Guard.Run("hover the Soul Link toggle", () => Hovered(badge, false));
        badge.GuiInput += input => Guard.Run("click the Soul Link toggle", () => Clicked(badge, input));

        // Last, so it draws over the flames.
        button.AddChild(badge);
    }

    private static ShaderMaterial IconMaterial()
    {
        var material = FlameShader.Create(IconShape);
        material.SetShaderParameter("button_rect", new Vector4(Wick.Position.X, Wick.Position.Y, Wick.Size.X, Wick.Size.Y));
        material.SetShaderParameter("rect_size", IconSize);
        return material;
    }

    /// <summary>
    /// Fits the flames to the button's art and puts the toggle above it. The flames trace the art's own outline when its
    /// pictures can be read, and its rectangle when not. Reading the outline only happens when the art changes size.
    /// </summary>
    private static void Layout(NConfirmButton button, bool force = false)
    {
        if (!GodotObject.IsInstanceValid(button))
        {
            return;
        }

        var art = ArtOf(button);
        var ring = button.GetNodeOrNull<ColorRect>(RingName);
        var badge = button.GetNodeOrNull<Control>(BadgeName);
        if (!force && button.HasMeta(ArtSizeMeta) && button.GetMeta(ArtSizeMeta).AsVector2() == art.Size)
        {
            return;
        }

        button.SetMeta(ArtSizeMeta, art.Size);
        var visible = art;
        if (ring is not null)
        {
            var skip = new Node?[] { ring, badge }.OfType<Node>().ToList();
            var outline = ButtonShape.Read(button, skip, RingSide, RingTop, RingBottom);
            if (!_shapeLogged)
            {
                _shapeLogged = true;
                MainFile.Logger.Info(outline is not null
                    ? $"Soul Link's flames trace the Embark button's art ({outline.Bounds.Size.X:0}x{outline.Bounds.Size.Y:0} of {art.Size.X:0}x{art.Size.Y:0})."
                    : $"Soul Link couldn't read the Embark button's art, so its flames follow the button's box. The button holds: {ButtonShape.Describe(button, skip)}.");
            }

            if (outline is not null)
            {
                ring.Position = outline.Area.Position;
                ring.Size = outline.Area.Size;
                FlameShader.Set(ring, "shape", outline.Texture);
                FlameShader.Set(ring, "shape_range", ButtonShape.Range);
                FlameShader.Set(ring, "use_shape", 1f);
                visible = outline.Bounds;
            }
            else
            {
                ring.Position = art.Position - new Vector2(RingSide, RingTop);
                ring.Size = art.Size + new Vector2(RingSide * 2, RingTop + RingBottom);
                FlameShader.Set(ring, "use_shape", 0f);
                FlameShader.Set(ring, "button_rect", new Vector4(
                    RingSide + RingInset,
                    RingTop + RingInset,
                    Math.Max(1, art.Size.X - RingInset * 2),
                    Math.Max(1, art.Size.Y - RingInset * 2)));
            }

            FlameShader.Set(ring, "rect_size", ring.Size);
        }

        button.SetMeta(ArtMeta, visible);
        if (badge is not null)
        {
            badge.Position = new Vector2(visible.Position.X + ((visible.Size.X - BadgeSize.X) / 2), visible.Position.Y - BadgeGap - BadgeSize.Y);
            badge.SetMeta(PlaceMeta, badge.Position);
        }
    }

    /// <summary>The visible part of the button's art, as the flames last traced it.</summary>
    private static Rect2 VisibleArtOf(NConfirmButton button) =>
        button.HasMeta(ArtMeta) ? button.GetMeta(ArtMeta).AsRect2() : ArtOf(button);

    /// <summary>The button's art in the button's own coordinates, or the whole button if the art has no size yet.</summary>
    private static Rect2 ArtOf(NConfirmButton button)
    {
        var art = VoteIcons.BoundsOf(button, button.GetNodeOrNull<Control>("Image"));
        return art.Size.X >= 1 && art.Size.Y >= 1 ? art : new Rect2(Vector2.Zero, button.Size);
    }

    /// <summary>Shows the current choice, with the flames lighting or going out if asked and the choice changed.</summary>
    private static void Apply(NConfirmButton button, bool animate)
    {
        if (button.GetNodeOrNull<Control>(BadgeName) is not { } badge || button.GetNodeOrNull<ColorRect>(RingName) is not { } ring)
        {
            return;
        }

        var lit = SoulLinkMode.Shown == true;
        var was = badge.GetMeta(LitMeta, false).AsBool();
        badge.SetMeta(LitMeta, lit);
        badge.MouseDefaultCursorShape = SoulLinkMode.IsHosting ? Control.CursorShape.PointingHand : Control.CursorShape.Arrow;
        Style(badge, lit);
        var icon = badge.GetNodeOrNull<ColorRect>(IconName);
        if (!animate || was == lit || !button.IsVisibleInTree())
        {
            SetFlame(ring, lit ? 1f : 0f);
            SetFlame(icon, lit ? 1f : 0f);
            return;
        }

        // While the button is slid away, as after clicking Embark, the change is still heard but not shown.
        var seen = button.IsEnabled;
        if (lit)
        {
            Light(ring, 0.32, 0.5);
            Light(icon, 0.22, 0.4);
            SfxCmd.Play(TickSound);
            SfxCmd.Play(IgniteSound, 0.8f);
            if (seen && NFireBurstVfx.Create(Vector2.Zero, BurstScale, FlameShader.Pink) is { } burst)
            {
                button.AddChild(burst);
                burst.GlobalPosition = button.GetGlobalTransform() * BottomCentre(VisibleArtOf(button));
            }
        }
        else
        {
            PutOut(ring, 0.4);
            PutOut(icon, 0.3);
            SfxCmd.Play(SnuffSound);
            if (seen && NFireSmokePuffVfx.Create(Vector2.Zero) is { } smoke)
            {
                button.AddChild(smoke);
                smoke.GlobalPosition = button.GetGlobalTransform() * TopCentre(VisibleArtOf(button));
                smoke.Scale = new Vector2(0.8f, 0.8f);
            }
        }
    }

    private static Vector2 BottomCentre(Rect2 art) => new(art.Position.X + art.Size.X / 2, art.End.Y);

    private static Vector2 TopCentre(Rect2 art) => new(art.Position.X + art.Size.X / 2, art.Position.Y);

    /// <summary>Colors the toggle for on or off: Necrobinder pink when on, ash gray when off.</summary>
    private static void Style(Control badge, bool lit)
    {
        if (badge.GetNodeOrNull<Panel>(PanelName)?.GetThemeStylebox("panel") is StyleBoxFlat box)
        {
            box.BorderColor = lit ? FlameShader.Pink : AshBorder;
        }

        if (badge.GetNodeOrNull<Label>(LabelName) is { } label)
        {
            label.AddThemeColorOverride("font_color", lit ? Cream : Ash);
            label.AddThemeColorOverride("font_outline_color", lit ? FlameShader.DeepPurple : Soot);
        }
    }

    /// <summary>Lights a flame: it flares up past full, then settles.</summary>
    private static void Light(ColorRect? flame, double rise, double settle)
    {
        if (Restart(flame, FlameTweenMeta) is not { } tween)
        {
            return;
        }

        tween.TweenMethod(Callable.From<float>(value => FlameShader.Set(flame, "strength", value)), FlameShader.StrengthOf(flame), Flare, rise)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        tween.TweenMethod(Callable.From<float>(value => FlameShader.Set(flame, "strength", value)), Flare, 1f, settle)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(Tween.EaseType.InOut);
    }

    /// <summary>Puts a flame out: it shrinks back into the button, faster as it goes.</summary>
    private static void PutOut(ColorRect? flame, double duration)
    {
        if (Restart(flame, FlameTweenMeta) is not { } tween)
        {
            return;
        }

        tween.TweenMethod(Callable.From<float>(value => FlameShader.Set(flame, "strength", value)), FlameShader.StrengthOf(flame), 0f, duration)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.In);
    }

    private static void SetFlame(ColorRect? flame, float strength)
    {
        if (flame is null || !GodotObject.IsInstanceValid(flame))
        {
            return;
        }

        Stop(flame, FlameTweenMeta);
        FlameShader.Set(flame, "strength", strength);
    }

    /// <summary>Fades the toggle and flames in or out, and lets the toggle be clicked only while it shows.</summary>
    private static void Show(NConfirmButton button, bool shown, bool instantly)
    {
        if (button.GetNodeOrNull<Control>(BadgeName) is not { } badge)
        {
            return;
        }

        badge.MouseFilter = shown ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        if (!shown)
        {
            NHoverTipSet.Remove(badge);
        }

        var target = shown ? 1f : 0f;
        var from = badge.GetMeta(ShownMeta, target).AsSingle();
        if (instantly || Restart(badge, FadeTweenMeta) is not { } tween)
        {
            Stop(badge, FadeTweenMeta);
            SetShown(button, badge, target);
            return;
        }

        tween.TweenMethod(Callable.From<float>(value => SetShown(button, badge, value)), from, target, 0.2);
    }

    private static void SetShown(NConfirmButton button, Control badge, float value)
    {
        if (!GodotObject.IsInstanceValid(badge))
        {
            return;
        }

        badge.SetMeta(ShownMeta, value);
        badge.Modulate = new Color(1f, 1f, 1f, value);
        FlameShader.Set(badge.GetNodeOrNull<ColorRect>(IconName), "visibility", value);
        if (GodotObject.IsInstanceValid(button))
        {
            FlameShader.Set(button.GetNodeOrNull<ColorRect>(RingName), "visibility", value);
        }
    }

    private static void Hovered(Control badge, bool hovered)
    {
        if (!hovered)
        {
            ScaleTo(badge, 1f);
            NHoverTipSet.Remove(badge);
            return;
        }

        if (SoulLinkMode.IsHosting)
        {
            ScaleTo(badge, 1.06f);
            SfxCmd.Play(HoverSound);
        }

        ShowTip(badge);
    }

    /// <summary>The host's click flips the choice when it's released over the toggle; a client's shakes the toggle.</summary>
    private static void Clicked(Control badge, InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            return;
        }

        badge.AcceptEvent();
        if (click.Pressed)
        {
            badge.SetMeta(PressedMeta, true);
            ScaleTo(badge, 0.95f);
            return;
        }

        var pressed = badge.GetMeta(PressedMeta, false).AsBool();
        badge.SetMeta(PressedMeta, false);
        var over = new Rect2(Vector2.Zero, badge.Size).HasPoint(click.Position);
        ScaleTo(badge, over && SoulLinkMode.IsHosting ? 1.06f : 1f);
        if (!pressed || !over || badge.GetParent() is not NConfirmButton { IsEnabled: true })
        {
            return;
        }

        if (SoulLinkMode.IsHosting)
        {
            SoulLinkMode.Toggle();
            ShowTip(badge);
        }
        else
        {
            Shake(badge);
        }
    }

    private static void ShowTip(Control badge)
    {
        NHoverTipSet.Remove(badge);
        var (title, text) = (SoulLinkMode.IsHosting, SoulLinkMode.Shown) switch
        {
            (true, true) => ("Soul Link: On", "Your choices are linked this run. Click to play without Soul Link."),
            (true, _) => ("Soul Link: Off", "This run is played without Soul Link. Click to link your choices."),
            (false, true) => ("Soul Link: On", "The host is linking this run. Only the host can change it."),
            (false, false) => ("Soul Link: Off", "The host is playing this run without Soul Link. Only the host can change it."),
            _ => ("Soul Link", "Waiting to hear from the host."),
        };
        NHoverTipSet.CreateAndShow(badge, PeekTips.Note(title, text), HoverTipAlignment.Left);
    }

    private static void ScaleTo(Control badge, float scale)
    {
        if (Restart(badge, ScaleTweenMeta) is { } tween)
        {
            tween.TweenProperty(badge, "scale", new Vector2(scale, scale), 0.08);
        }
    }

    /// <summary>A quick shake, for a client trying to change the host's choice.</summary>
    private static void Shake(Control badge)
    {
        if (Restart(badge, ShakeTweenMeta) is not { } tween)
        {
            return;
        }

        var x = badge.GetMeta(PlaceMeta, badge.Position).AsVector2().X;
        foreach (var offset in new[] { -6f, 6f, -4f, 3f, 0f })
        {
            tween.TweenProperty(badge, "position:x", x + offset, 0.04);
        }
    }

    /// <summary>Stops a node's running tween of one kind and starts a new one in its place.</summary>
    private static Tween? Restart(Node? node, string meta)
    {
        if (node is null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree())
        {
            return null;
        }

        Stop(node, meta);
        var tween = node.CreateTween();
        node.SetMeta(meta, tween);
        return tween;
    }

    private static void Stop(Node node, string meta)
    {
        if (node.HasMeta(meta) && node.GetMeta(meta).AsGodotObject() is Tween running && GodotObject.IsInstanceValid(running))
        {
            running.Kill();
        }
    }
}

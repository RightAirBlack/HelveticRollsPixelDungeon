using Godot;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 复刻原版 AboutScene 并新增顶部 Helvetic Roll's PD 作者与开源协议区块的「关于」全屏弹窗。
/// </summary>
public partial class AboutDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private PixelArchsBackground _archs = null!;
    private Control _centerWrap = null!;
    private VBoxContainer _contentBox = null!;
    private TextureButton _exitBtn = null!;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetReadingTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        _archs = new PixelArchsBackground { DarknessAlpha = 0.53f };
        AddChild(_archs);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = MouseFilterEnum.Stop
        };
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(scroll);

        var outerCenter = new CenterContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        scroll.AddChild(outerCenter);

        var pad = new MarginContainer();
        pad.AddThemeConstantOverride("margin_top", GamePlatform.IsAndroid ? 44 : 28);
        pad.AddThemeConstantOverride("margin_bottom", 28);
        pad.AddThemeConstantOverride("margin_left", 16);
        pad.AddThemeConstantOverride("margin_right", 16);
        outerCenter.AddChild(pad);

        _centerWrap = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        _centerWrap.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        pad.AddChild(_centerWrap);

        _contentBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _contentBox.AddThemeConstantOverride("separation", 10);
        _centerWrap.AddChild(_contentBox);

        _exitBtn = PixelUiFactory.CreateExitButton(2, Close);
        _exitBtn.SetAnchorsPreset(LayoutPreset.TopRight);
        _exitBtn.GrowHorizontal = GrowDirection.Begin;
        _exitBtn.OffsetLeft = -_exitBtn.CustomMinimumSize.X;
        _exitBtn.OffsetRight = 0f;
        _exitBtn.OffsetTop = 0f;
        _exitBtn.OffsetBottom = _exitBtn.CustomMinimumSize.Y;
        AddChild(_exitBtn);

        PixelUiFactory.ConfigureFullscreenModal(this, menu: true);
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += () => { if (Visible) Rebuild(); };
    }

    public void Open()
    {
        Rebuild();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    private void Rebuild()
    {
        var (viewSize, scale) = PixelUiFactory.MenuLayout(this);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        float colW = GamePlatform.IsAndroid ? 340f : MathF.Max(260f, 120f * scale);
        landscape &= viewSize.X >= 600f;
        float fullW = MathF.Min(viewSize.X - 32f, landscape ? colW * 2f : colW);
        _centerWrap.CustomMinimumSize = new Vector2(fullW, 0f);

        var exitTex = PixelUiFactory.GetIcon(UiIcon.Exit, Math.Max(1, scale));
        if (exitTex != null) _exitBtn.TextureNormal = exitTex;
        _exitBtn.CustomMinimumSize = new Vector2(20f * scale, 20f * scale);
        _exitBtn.OffsetLeft = -_exitBtn.CustomMinimumSize.X;
        _exitBtn.OffsetBottom = _exitBtn.CustomMinimumSize.Y;

        foreach (Node child in _contentBox.GetChildren())
            child.QueueFree();

        // 1. 顶部：Helvetic Roll's Pixel Dungeon 本项目署名区块
        BuildAuthorTopBlock(scale);
        AddDivider();

        // 2. 版权与开源协议（GNU GPLv3 + Godot MIT）
        BuildLicenseBlock(scale);
        AddDivider();

        // 3. Shattered Pixel Dungeon Credits（复刻 AboutScene.java）
        BuildCreditsSection(
            scale,
            landscape,
            new Color(0x33 / 255f, 0xCC / 255f, 0xFF / 255f),
            "Shattered Pixel Dungeon",
            PixelUiFactory.GetIcon(UiIcon.Shpx, Math.Clamp(scale, 2, 3)),
            "$ui.about.shpx_body",
            "ShatteredPixel.com",
            "https://ShatteredPixel.com",
            [
                ("Splash Art & Design:", PixelUiFactory.GetIcon(UiIcon.Aleks, 2), "Aleksandar Komitov", "akomitov.artstation.com", "https://akomitov.artstation.com/"),
                ("Sound Effects:", PixelUiFactory.GetIcon(UiIcon.Celesti, 1), "Celesti", "s9menine.itch.io", "https://s9menine.itch.io"),
                ("Music:", PixelUiFactory.GetIcon(UiIcon.Kristjan, 1), "Kristjan Haaristo", "youtube.com/@kristjan...", "https://www.youtube.com/@kristjanthomashaaristo")
            ]);
        AddDivider();

        // 4. Pixel Dungeon Credits
        BuildCreditsSection(
            scale,
            landscape,
            new Color(0x55 / 255f, 0xAA / 255f, 1f),
            "Pixel Dungeon",
            PixelUiFactory.GetIcon(UiIcon.Wata, Math.Clamp(scale, 2, 3)),
            "$ui.about.wata_body",
            "watabou.itch.io",
            "https://watabou.itch.io/",
            [
                ("Music:", PixelUiFactory.GetIcon(UiIcon.CubeCode, 1), "Cube Code", null, null)
            ]);
        AddDivider();

        // 5. libGDX（原版引擎历史署名）
        BuildCreditsSection(
            scale,
            landscape,
            new Color(0xE4 / 255f, 0x4D / 255f, 0x3C / 255f),
            "libGDX",
            PixelUiFactory.GetIcon(UiIcon.Libgdx, Math.Clamp(scale, 2, 3)),
            "$ui.about.libgdx_body",
            "libgdx.com",
            "https://libgdx.com/",
            [
                ("Pixel Dungeon GDX:", PixelUiFactory.GetIcon(UiIcon.Arcnor, 1), "Edu García", "gamedev.place/@arcnor", "https://mastodon.gamedev.place/@arcnor"),
                ("Shattered GDX Help:", PixelUiFactory.GetIcon(UiIcon.Purigro, 1), "Kevin MacMartin", "github.com/prurigro", "https://github.com/prurigro/")
            ]);
        AddDivider();

        // 6. Transifex 志愿翻译致谢
        BuildSimpleTextBlock(
            null,
            new Color(1f, 0.88f, 0.45f),
            _app.Text("ui.about.transifex_body"),
            "transifex.com/shattered-pixel/...",
            "https://explore.transifex.com/shattered-pixel/shattered-pixel-dungeon/");
        AddDivider();

        // 7. Freesound.org CC-BY & CC0 完整音效归属
        BuildSimpleTextBlock(
            null,
            new Color(1f, 0.88f, 0.45f),
            _app.Text("ui.about.freesound_header") + "\n\n" +
            "Creative Commons Attribution License:\n" +
            "SFX ATTACK SWORD 001.wav by JoelAudio\n" +
            "Pack: Slingshots and Longbows by saturdaysoundguy\n" +
            "Cracking/Crunching, A.wav by InspectorJ\n" +
            "Extracting a sword.mp3 by Taira Komori\n" +
            "Pack: Uni Sound Library by timmy h123\n\n" +
            "Creative Commons Zero License:\n" +
            "Pack: Movie Foley: Swords by Black Snow\n" +
            "machine gun shot 2.flac by qubodup\n" +
            "m240h machine gun burst 4.flac by qubodup\n" +
            "Pack: Onomatopoeia by Adam N\n" +
            "Pack: Watermelon by lolamadeus\n" +
            "metal chain by Mediapaja2009\n" +
            "Pack: Sword Clashes Pack by JohnBuhr\n" +
            "Pack: Metal Clangs and Pings by wilhellboy\n" +
            "Pack: Stabbing Stomachs & Crushing Skulls by TheFilmLook\n" +
            "Sheep bleating by zachrau\n" +
            "Lemon,Juicy,Squeeze,Fruit.wav by Filipe Chagas\n" +
            "Lemon,Squeeze,Squishy,Fruit.wav by Filipe Chagas",
            "www.freesound.org",
            "https://www.freesound.org");
    }

    private void BuildAuthorTopBlock(int scale)
    {
        var card = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        card.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, Math.Clamp(scale, 2, 3), Colors.White, 14, 12));
        _contentBox.AddChild(card);

        var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 8);
        card.AddChild(vbox);

        var title = new Label
        {
            Text = "Helvetic Roll's Pixel Dungeon",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        vbox.AddChild(title);

        if (PixelUiFactory.LoadRawTexture(PixelUiFactory.AuthorAvatarPath) is { } avatarTex)
        {
            vbox.AddChild(CreateFlaredAvatar(
                avatarTex,
                new Vector2(84f, 84f),
                new Color(1f, 0.86f, 0.36f, 0.95f),
                flareRadius: 68f,
                pixelArt: false));
        }

        var authorLine = new PixelRichText { BaseFontSize = 16, MouseFilter = MouseFilterEnum.Ignore };
        authorLine.SetRichText("[center][color #FFE488]Author:[/color] Right Air Black[/center]");
        vbox.AddChild(authorLine);

        var poweredRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        poweredRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(poweredRow);

        var poweredLbl = new Label { Text = "Powered-By:" };
        poweredLbl.AddThemeFontSizeOverride("font_size", 15);
        poweredLbl.AddThemeColorOverride("font_color", new Color(0x88 / 255f, 0xCC / 255f, 1f));
        poweredRow.AddChild(poweredLbl);
        poweredRow.AddChild(CreateBrandChip("Godot", PixelUiFactory.GodotIconPath));

        var assistedRow = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.Center };
        assistedRow.AddThemeConstantOverride("h_separation", 10);
        assistedRow.AddThemeConstantOverride("v_separation", 4);
        vbox.AddChild(assistedRow);

        var assistedLbl = new Label { Text = "Assisted-By:" };
        assistedLbl.AddThemeFontSizeOverride("font_size", 15);
        assistedLbl.AddThemeColorOverride("font_color", new Color(0xB8 / 255f, 0xF2 / 255f, 0xA6 / 255f));
        assistedRow.AddChild(assistedLbl);
        assistedRow.AddChild(CreateBrandChip("Antigravity", PixelUiFactory.AntigravityIconPath));
        assistedRow.AddChild(CreateBrandChip("Codex", PixelUiFactory.CodexIconPath));

        var verLbl = new Label
        {
            Text = _app.AppVersion,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        verLbl.AddThemeFontSizeOverride("font_size", 13);
        verLbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.75f, 0.78f));
        vbox.AddChild(verLbl);
    }

    private static Control CreateFlaredAvatar(
        Texture2D texture,
        Vector2 avatarSize,
        Color flareColor,
        float flareRadius,
        bool pixelArt)
    {
        float wrapH = MathF.Max(avatarSize.Y + 12f, flareRadius * 1.55f);
        var holder = new Control
        {
            CustomMinimumSize = new Vector2(flareRadius * 2f, wrapH),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore
        };

        var flare = new PixelFlareControl
        {
            Rays = 7,
            Radius = flareRadius,
            AngularSpeedDeg = 20f,
            FlareColor = flareColor,
            LightMode = true
        };
        flare.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        holder.AddChild(flare);

        var avatar = new TextureRect
        {
            Texture = texture,
            CustomMinimumSize = avatarSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = pixelArt ? TextureFilterEnum.Nearest : TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore
        };
        avatar.SetAnchorsPreset(LayoutPreset.Center);
        avatar.OffsetLeft = -avatarSize.X * 0.5f;
        avatar.OffsetRight = avatarSize.X * 0.5f;
        avatar.OffsetTop = -avatarSize.Y * 0.5f;
        avatar.OffsetBottom = avatarSize.Y * 0.5f;
        holder.AddChild(avatar);

        return holder;
    }

    private static Control CreateBrandChip(string name, string iconPath)
    {
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 5);

        if (PixelUiFactory.LoadRawTexture(iconPath) is { } iconTex)
        {
            row.AddChild(new TextureRect
            {
                Texture = iconTex,
                CustomMinimumSize = new Vector2(22f, 22f),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Linear,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore
            });
        }

        var nameLbl = new Label { Text = name, VerticalAlignment = VerticalAlignment.Center };
        nameLbl.AddThemeFontSizeOverride("font_size", 15);
        nameLbl.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.96f));
        row.AddChild(nameLbl);
        return row;
    }

    private void BuildLicenseBlock(int scale)
    {
        var card = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        card.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.WindowSilver, Math.Clamp(scale, 2, 3), Colors.White, 12, 10));
        _contentBox.AddChild(card);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        card.AddChild(vbox);

        var title = new Label
        {
            Text = _app.Text("ui.about.license_title"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        vbox.AddChild(title);

        var body = new PixelRichText { BaseFontSize = 14, MouseFilter = MouseFilterEnum.Ignore };
        body.SetRichText("$ui.about.license_body");
        vbox.AddChild(body);

        var linkRow = new HFlowContainer { Alignment = FlowContainer.AlignmentMode.Center };
        linkRow.AddThemeConstantOverride("h_separation", 12);
        vbox.AddChild(linkRow);
        linkRow.AddChild(CreateLinkButton("GNU GPLv3", "https://www.gnu.org/licenses/gpl-3.0.html", new Color(1f, 0.88f, 0.45f)));
        linkRow.AddChild(CreateLinkButton("Godot MIT License", "https://godotengine.org/license", new Color(0.55f, 0.84f, 1f)));
    }

    private void BuildCreditsSection(
        int scale,
        bool landscape,
        Color highlight,
        string mainTitle,
        Texture2D? mainAvatar,
        string mainBody,
        string? mainLinkText,
        string? mainLinkUrl,
        (string Role, Texture2D? Avatar, string Name, string? LinkText, string? LinkUrl)[] subCredits)
    {
        var row = new GridContainer { Columns = landscape && subCredits.Length > 0 ? 2 : 1 };
        row.AddThemeConstantOverride("h_separation", 16);
        row.AddThemeConstantOverride("v_separation", 10);
        _contentBox.AddChild(row);

        var mainBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center
        };
        mainBox.AddThemeConstantOverride("separation", 6);
        row.AddChild(mainBox);

        var titleLbl = new Label
        {
            Text = mainTitle,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 18);
        titleLbl.AddThemeColorOverride("font_color", highlight);
        mainBox.AddChild(titleLbl);

        if (mainAvatar != null)
        {
            Vector2 avSize = mainAvatar.GetSize();
            float flareR = MathF.Max(42f, MathF.Max(avSize.X, avSize.Y) * 1.15f);
            mainBox.AddChild(CreateFlaredAvatar(
                mainAvatar,
                avSize,
                new Color(highlight.R, highlight.G, highlight.B, 0.9f),
                flareR,
                pixelArt: true));
        }

        var bodyLbl = new PixelRichText { BaseFontSize = 14, MouseFilter = MouseFilterEnum.Ignore };
        bodyLbl.SetRichText($"[center]{mainBody}[/center]");
        mainBox.AddChild(bodyLbl);

        if (!string.IsNullOrEmpty(mainLinkText) && !string.IsNullOrEmpty(mainLinkUrl))
        {
            var linkBtn = CreateLinkButton(mainLinkText, mainLinkUrl, highlight);
            linkBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            mainBox.AddChild(linkBtn);
        }

        if (subCredits.Length > 0)
        {
            var subCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            subCol.AddThemeConstantOverride("separation", 8);
            row.AddChild(subCol);

            foreach (var sub in subCredits)
            {
                var subRow = new HBoxContainer();
                subRow.AddThemeConstantOverride("separation", 8);
                subCol.AddChild(subRow);

                if (sub.Avatar != null)
                {
                    var av = new TextureRect
                    {
                        Texture = sub.Avatar,
                        MouseFilter = MouseFilterEnum.Ignore,
                        CustomMinimumSize = new Vector2(32f, 32f),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TextureFilter = TextureFilterEnum.Nearest
                    };
                    subRow.AddChild(av);
                }

                var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                infoCol.AddThemeConstantOverride("separation", 2);
                subRow.AddChild(infoCol);

                var roleLbl = new Label { Text = sub.Role };
                roleLbl.AddThemeFontSizeOverride("font_size", 13);
                roleLbl.AddThemeColorOverride("font_color", highlight);
                infoCol.AddChild(roleLbl);

                var nameLbl = new Label { Text = sub.Name };
                nameLbl.AddThemeFontSizeOverride("font_size", 14);
                infoCol.AddChild(nameLbl);

                if (!string.IsNullOrEmpty(sub.LinkText) && !string.IsNullOrEmpty(sub.LinkUrl))
                {
                    var subLink = CreateLinkButton(sub.LinkText, sub.LinkUrl, highlight);
                    subLink.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                    infoCol.AddChild(subLink);
                }
            }
        }
    }

    private void BuildSimpleTextBlock(string? title, Color highlight, string body, string? linkText, string? linkUrl)
    {
        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        _contentBox.AddChild(vbox);

        if (!string.IsNullOrEmpty(title))
        {
            var t = new Label { Text = title, HorizontalAlignment = HorizontalAlignment.Center };
            t.AddThemeFontSizeOverride("font_size", 17);
            t.AddThemeColorOverride("font_color", highlight);
            vbox.AddChild(t);
        }

        var lbl = new Label
        {
            Text = body,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        lbl.AddThemeFontSizeOverride("font_size", 13);
        lbl.AddThemeColorOverride("font_color", new Color(0.88f, 0.88f, 0.90f));
        vbox.AddChild(lbl);

        if (!string.IsNullOrEmpty(linkText) && !string.IsNullOrEmpty(linkUrl))
        {
            var btn = CreateLinkButton(linkText, linkUrl, highlight);
            btn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            vbox.AddChild(btn);
        }
    }

    private void AddDivider()
    {
        _contentBox.AddChild(new ColorRect
        {
            Color = new Color(0.28f, 0.28f, 0.30f),
            CustomMinimumSize = new Vector2(0f, 1f),
            MouseFilter = MouseFilterEnum.Ignore
        });
    }

    private static Button CreateLinkButton(string text, string url, Color color)
    {
        var btn = new Button
        {
            Text = text,
            Flat = true,
            CustomMinimumSize = new Vector2(0, GamePlatform.IsAndroid ? 32 : 0),
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        btn.AddThemeFontSizeOverride("font_size", 13);
        btn.AddThemeColorOverride("font_color", color);
        btn.AddThemeColorOverride("font_hover_color", color.Lightened(0.25f));
        btn.Pressed += () => OS.ShellOpen(url);
        return btn;
    }
}

using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Audio;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Input;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版桌面/移动双端手感的地牢主场景控制器：
/// - 根节点 MouseFilter = Ignore，确保所有空余屏幕点击穿透到 DungeonInputController；
/// - 左上 StatusPane（点击头像开 WndHero，点击 Buff 图标开 WndInfoBuff）；
/// - 右上角显示楼层和版本号，日志与菜单按钮共用底板；
/// - 顶部居中 BossHealthBar；
/// - 底部 Toolbar（Wait/Search/4 快捷栏支持空槽直选绑定与右键解绑/Bag + 可翻转的拾取、楼梯、攻击与换手标签）；
/// - 拾取物品在 HudLayer 播放从地面格飞入背包按钮的原版抛物线动画。
/// </summary>
public partial class DungeonSceneController : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private GameSession _session = null!;
    private int _uiScale = 3;
    private int _interfaceSize = 2;

    private CanvasLayer _hudLayer = null!;
    private CanvasLayer _modalLayer = null!;
    private Control? _stepDialog;
    private DungeonRenderer _renderer = null!;
    private DungeonCamera _camera = null!;
    private DungeonInputController _input = null!;

    // 左上 StatusPane
    private Control _hpClip = null!;
    private Control _expClip = null!;
    private Label _hpText = null!;
    private Label _expText = null!;
    private Label _levelText = null!;
    private HBoxContainer _buffIconsBox = null!;
    private bool _lowHpWarnPulse;
    private int _lastAvatarTier = -1;
    private TextureRect _avatarRect = null!;
    private Button _avatarBtn = null!;
    private TurnClockIndicator _turnClock = null!;

    // 顶部居中 BossHealthBar
    private Control _bossBarRoot = null!;
    private Control _bossHpClip = null!;
    private Label _bossHpText = null!;
    private bool _bossEncounteredOnFloor;
    private CenterContainer _examineAnchor = null!;
    private PanelContainer _examineBanner = null!;
    private Label _examineLabel = null!;
    private Button _examineSwitchBtn = null!;

    // 右上 MenuPane
    private TextureButton _depthDisplay = null!;
    private TextureRect _depthIcon = null!;
    private Button _logBtn = null!;
    private TextureRect _journalIcon = null!;
    private readonly TextureRect[] _keyIcons = new TextureRect[6];
    private Button _menuBtn = null!;

    // 底部日志 + Toolbar
    private PixelRichText _recentLogView = null!;
    private const int MaxRecentLogs = 4;
    private readonly List<(string Source, object? Args)> _logHistory = [];
    private readonly QuickSlotUi[] _quickSlots = new QuickSlotUi[Inventory.QuickSlotsPerPage];
    private readonly ItemSpriteControl[] _slotPreview = new ItemSpriteControl[Inventory.QuickSlotsPerPage];
    private int _pageStart;
    private int OtherPageStart => Inventory.QuickSlotsPerPage - _pageStart;
    private Button _pageButton = null!;
    private BoxContainer _slotStrip = null!;
    private HBoxContainer _toolbarRow = null!;
    private HBoxContainer _aboveBar = null!;
    private Control _contextHolder = null!;
    private Button _waitBtn = null!;
    private Button _searchBtn = null!;
    private Button _exploreBtn = null!;
    private Button _bagBtn = null!;
    private ActionTag _switchWeaponTag = null!;
    private ActionTag _lootTag = null!;
    private ActionTag _attackTag = null!;
    private string? _attackTargetId;

    // 原版模态弹窗与过渡层
    private JournalDialog _journalDialog = null!;
    private RankingsDialog _rankingsDialog = null!;
    private HeroInfoDialog _heroInfoDialog = null!;
    private BuffInfoDialog _buffInfoDialog = null!;
    private InventoryDialog _inventoryDialog = null!;
    private AlchemyPotDialog _alchemyPotDialog = null!;
    private SettingsDialog _settingsDialog = null!;
    private CellInfoDialog _cellInfoDialog = null!;

    private ItemInstance? _pendingTargetItem;
    private TargetingActionKind _pendingTargetKind;

    private Control _pauseOverlay = null!;
    private VBoxContainer _pauseButtonsBox = null!;

    private Control _endOverlay = null!;
    private TextureRect _endBanner = null!;
    private Label _endTitle = null!;
    private Label _endDesc = null!;
    private Button _endRankingsBtn = null!;
    private Button _endMenuBtn = null!;

    private ColorRect _transitionFade = null!;
    private Label _transitionLabel = null!;
    private FloatingTextLayer _floatingTextLayer = null!;

    private readonly List<IDisposable> _subscriptions = [];
    private float _warnTimer;

    // 底部等待/放大镜按钮长按检测
    private bool _waitBtnHeld;
    private double _waitBtnHoldTime;
    private bool _waitBtnTriggeredLong;
    private bool _searchBtnHeld;
    private double _searchBtnHoldTime;
    private bool _searchBtnTriggeredLong;

    private sealed class QuickSlotUi
    {
        public required Button Button { get; init; }
        public required ItemSpriteControl ItemSprite { get; init; }
        public required ItemSlotBadgeOverlay Badges { get; init; }
    }

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        // 关键：根节点必须 Ignore，否则会全屏吃掉鼠标点击，导致地牢地图无法点击！
        MouseFilter = MouseFilterEnum.Ignore;

        _session = _app.CurrentSession ?? _app.StartNewGame(1);

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        _uiScale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        _interfaceSize = _app.Settings.InterfaceSize;

        BuildWorldNodes();
        BuildHud();
        BuildOverlays();
        BindSessionEvents();

        _app.Settings.Changed += OnSettingsChanged;
        AudioManager.Instance.BindSession(_session);
        _renderer.BindSession(_session);
        _camera.SnapToWorld(DungeonRenderer.GridToWorldCenter(_session.Hero.Position));

        _input.Session = _session;
        _input.Renderer = _renderer;
        _input.Camera = _camera;
        _input.InventoryToggleRequested += ToggleInventory;
        _input.HeroInfoToggleRequested += () => OpenHeroInfo(0);
        _input.JournalToggleRequested += ToggleJournal;
        _input.PauseMenuToggleRequested += HandleEscapePressed;
        _input.ShortWaitRequested += ShortWait;
        _input.SearchButtonRequested += OnExamineOrSearchPressed;
        _input.DirectSearchRequested += RunDirectSearch;
        _input.CellExamined += HandleExamineCell;
        _input.DoorMessage += key => AppendLog("$" + key);
        _input.StepConfirmationRequested += ConfirmStep;
        _input.ExamineCancelled += CancelCellSelection;
        _input.CellTargeted += HandleTargetCell;
        _input.TargetCancelled += CancelCellSelection;
        _input.QuickSlotRequested += slot => TriggerQuickSlot(_pageStart + slot);
        _input.ItemPickedUp += PlayPickupFlightAnimation;
        _input.CommandExecuted += RefreshHud;
        _input.RestingChanged += sleeping => _renderer.SetSleeping(sleeping);
        _input.RestingMessage += key => AppendLog($"${key}");
        _input.AutoExploreMessage += key => AppendLog($"${key}");
        _renderer.FloatingTextRequested += SpawnScreenFloatingText;
        _renderer.HeroAnimationFinished += CompletePendingWorldTurnsIfReady;

        AppendLog("$ui.welcome");
        foreach (var warn in _app.PendingLoadWarnings)
            AppendLog("$ui.slots.mod_warning", new { message = GameApp.EscapeRichTextLiteral(warn.Message) });

        PlayFloorIntro(_session.Map.Depth, announceFeeling: _session.Scheduler.Time <= 0);
        RefreshHud();
    }

    public override void _Process(double delta)
    {
        if (_session.HasPendingWorldTurns && !_renderer.IsHeroAnimating)
            CompletePendingWorldTurnsIfReady();

        if (IsInstanceValid(_input) && IsInstanceValid(_renderer))
            _input.IsAnimationBlocking = _renderer.IsVisualTimelineBusy || _session.HasPendingWorldTurns;

        if (_lowHpWarnPulse)
        {
            _warnTimer += (float)delta * 4.5f;
            float pulse = 0.55f + 0.45f * Mathf.Sin(_warnTimer);
            _avatarRect.Modulate = new Color(1f, pulse, pulse, 1f);
        }
        else if (_session.Hero.IsAlive)
        {
            _avatarRect.Modulate = Colors.White;
        }

        bool ready = CanUseTags();
        _lootTag.Update(ready, delta);
        _attackTag.Update(ready, delta);
        _switchWeaponTag.Update(ready, delta);

        _turnClock?.UpdateState(_session.Scheduler.Time, _session.Hero.IsAlive && _input.IsBusy, (float)delta);

        // 工具栏按钮长按判定：等待按钮 >=0.45s 睡眠，放大镜 >=0.45s 直接搜索
        const double HoldThreshold = 0.45;
        if (_waitBtnHeld && !_waitBtnTriggeredLong)
        {
            _waitBtnHoldTime += delta;
            if (_waitBtnHoldTime >= HoldThreshold)
            {
                _waitBtnTriggeredLong = true;
                _input.StartResting();
            }
        }
        if (_searchBtnHeld && !_searchBtnTriggeredLong)
        {
            _searchBtnHoldTime += delta;
            if (_searchBtnHoldTime >= HoldThreshold)
            {
                _searchBtnTriggeredLong = true;
                RunDirectSearch();
            }
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest &&
            !(what == NotificationApplicationPaused && GamePlatform.IsAndroid)) return;
        if (_app.CurrentSession is not { State: SessionState.Playing } || !IsInstanceValid(_input)) return;
        _waitBtnHeld = _searchBtnHeld = false;
        _input.ResetTouch();
        _input.ClearHeldInputs();
        _input.CancelAutoWalk();
        try
        {
            if (!_app.SaveCurrentSlot()) GD.PushWarning("[Save] Could not save the active slot.");
        }
        catch (Exception ex) { GD.PushError($"[Save] Background save failed: {ex}"); }
    }

    public override void _ExitTree()
    {
        AudioManager.Instance.UnbindSession();
        _app.Settings.Changed -= OnSettingsChanged;
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
    }

    private void OnSettingsChanged()
    {
        if (!IsInsideTree()) return;
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int nextScale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int nextMode = _app.Settings.InterfaceSize;

        if (nextScale != _uiScale || nextMode != _interfaceSize)
        {
            _uiScale = nextScale;
            _interfaceSize = nextMode;
            bool reopenSettings = IsInstanceValid(_settingsDialog) && _settingsDialog.Visible;
            RebuildHudAndOverlays(reopenSettings);
            return;
        }

        LayoutToolbar();
        _renderer.UpdateFogOfWar(_session.Map);
        RefreshHud();
    }

    private void RebuildHudAndOverlays(bool reopenSettings)
    {
        _developerDialog = null;
        _selectionInfo = null;
        if (IsInstanceValid(_hudLayer))
        {
            RemoveChild(_hudLayer);
            _hudLayer.QueueFree();
        }
        if (IsInstanceValid(_modalLayer))
        {
            RemoveChild(_modalLayer);
            _modalLayer.QueueFree();
        }

        BuildHud();
        BuildOverlays();
        RefreshHud();
        RefreshRecentLogs();

        if (reopenSettings)
            _settingsDialog.Open();
        UpdateBlockingState();
    }

    private void BuildWorldNodes()
    {
        var worldRoot = new Node2D { Name = "WorldRoot" };
        AddChild(worldRoot);

        _camera = new DungeonCamera { Name = "DungeonCamera" };
        worldRoot.AddChild(_camera);

        _renderer = new DungeonRenderer { Name = "DungeonRenderer" };
        worldRoot.AddChild(_renderer);

        _input = new DungeonInputController { Name = "DungeonInput" };
        AddChild(_input);
    }

    private void BuildHud()
    {
        _hudLayer = new CanvasLayer { Name = "HudLayer", Layer = 5 };
        AddChild(_hudLayer);

        var root = new Control { Theme = ThemeFactory.GetDefaultTheme(), MouseFilter = MouseFilterEnum.Ignore };
        _hudLayer.AddChild(root);
        if (GamePlatform.IsAndroid)
            root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        else PixelUiFactory.ConfigureFullscreenModal(root);

        _floatingTextLayer = new FloatingTextLayer { Name = "FloatingTextLayer" };
        root.AddChild(_floatingTextLayer);

        BuildStatusPane(root);
        BuildBossBar(root);
        BuildMenuPane(root);
        BuildBottomHud(root);
        BuildTransitionOverlay(_hudLayer);
    }

    private void BuildExamineBanner(Control parent)
    {
        _examineBanner = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _examineBanner.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, Math.Clamp(_uiScale, 2, 3), Colors.White, 12, 6));
        _examineBanner.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        parent.AddChild(_examineBanner);

        _examineLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _examineLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 4 + 3, 13, 26));
        _examineLabel.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.45f));
        _examineLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _examineLabel.AddThemeConstantOverride("outline_size", 2);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        _examineBanner.AddChild(row);
        row.AddChild(_examineLabel);

        _examineSwitchBtn = new Button
        {
            Text = _app.Text(DeveloperUi.SwitchTarget),
            Visible = false,
            FocusMode = FocusModeEnum.None,
            MouseFilter = MouseFilterEnum.Stop
        };
        int btnScale = Math.Clamp(_uiScale, 2, 3);
        _examineSwitchBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(btnScale * 4 + 3, 13, 18));
        PixelUiFactory.ApplyButtonChrome(_examineSwitchBtn, ChromeType.GreyButton, btnScale, 6, 3);
        _examineSwitchBtn.Pressed += SwitchDeveloperPlacementTarget;
        row.AddChild(_examineSwitchBtn);

        var cancelBtn = PixelUiFactory.CreateCloseButton(_uiScale);
        cancelBtn.CustomMinimumSize = Vector2.One * Math.Max(32, 15 * _uiScale);
        cancelBtn.StretchMode = TextureButton.StretchModeEnum.KeepCentered;
        cancelBtn.FocusMode = FocusModeEnum.None;
        cancelBtn.TooltipText = _app.Text("ui.cancel");
        cancelBtn.Pressed += CancelCellSelection;
        row.AddChild(cancelBtn);
        if (GamePlatform.IsAndroid)
        {
            _examineLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            // 宽度由提示条剩余空间决定，长文本换行后关闭按钮仍在标签组之外。
            void FitPrompt()
            {
                var font = _examineLabel.GetThemeFont("font");
                int fontSize = _examineLabel.GetThemeFontSize("font_size");
                float textWidth = font.GetStringSize(_examineLabel.Text, fontSize: fontSize).X;
                float margin = _examineBanner.GetThemeStylebox("panel").GetMinimumSize().X;
                float extra = _examineSwitchBtn.Visible ? _examineSwitchBtn.GetCombinedMinimumSize().X + 8f : 0f;
                float available = parent.Size.X - margin - cancelBtn.GetCombinedMinimumSize().X - extra - 12;
                float width = Math.Clamp(MathF.Ceiling(textWidth), 1, Math.Max(1, available));
                if (!Mathf.IsEqualApprox(_examineLabel.CustomMinimumSize.X, width))
                    _examineLabel.CustomMinimumSize = new Vector2(width, 0);
            }
            parent.Resized += FitPrompt;
            _examineLabel.MinimumSizeChanged += FitPrompt;
            _examineBanner.VisibilityChanged += FitPrompt;
        }
    }

    /// <summary>手机使用小状态栏切片，经验条按可用屏宽伸缩；桌面保留双行数值和固定宽度。</summary>
    /// <param name="root">随游戏视口伸缩的 HUD 根控件。</param>
    private void BuildStatusPane(Control root)
    {
        bool compact = GamePlatform.IsAndroid;
        Vector2 hpOrigin = new Vector2(30, compact ? 3 : 19) * _uiScale;
        Vector2 hpSize = (compact ? new Vector2(50, 4) : new Vector2(128, 9)) * _uiScale;
        var container = new Control
        {
            Position = compact ? Vector2.Zero : new Vector2(8f, 8f),
            Size = new Vector2(172f * _uiScale, 39f * _uiScale + 30f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        root.AddChild(container);
        if (compact)
        {
            container.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
            container.OffsetBottom = 32 * _uiScale;
        }

        var bg = new Panel
        {
            Size = new Vector2(160f * _uiScale, (compact ? 36f : 39f) * _uiScale),
            MouseFilter = compact ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop
        };
        bg.AddThemeStyleboxOverride("panel",
            PixelUiFactory.CreateNinePatchStyle(
                PixelUiFactory.StatusPanePath,
                compact ? new Rect2I(0, 0, 128, 36) : new Rect2I(0, 64, 41, 39),
                compact ? 85 : 33, 0, compact ? 42 : 4, 0, _uiScale, Colors.White, 0, 0));
        container.AddChild(bg);
        if (compact)
        {
            bg.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
            bg.OffsetBottom = 36 * _uiScale;
        }

        _avatarRect = new TextureRect
        {
            Position = new Vector2(9, compact ? 9 : 8) * _uiScale,
            Size = new Vector2(11f * _uiScale, 15f * _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        container.AddChild(_avatarRect);
        _lastAvatarTier = -1;
        RefreshAvatar();

        // 头像区透明热区按钮：点击弹出 WndHero
        _avatarBtn = new Button
        {
            Flat = true,
            Position = Vector2.Zero,
            Size = new Vector2(30, compact ? 31 : 39) * _uiScale,
            MouseFilter = MouseFilterEnum.Stop,
            TooltipText = _app.Text("ui.hero_info.tab_stats")
        };
        _avatarBtn.Pressed += () => OpenHeroInfo(0);
        container.AddChild(_avatarBtn);
        if (compact)
        {
            var healthButton = new Button { Flat = true, Position = new Vector2(30, 0) * _uiScale,
                Size = new Vector2(50, 9) * _uiScale };
            healthButton.Pressed += () => OpenHeroInfo(0);
            container.AddChild(healthButton);
        }

        // 使用 ClipContents 容器承载满宽像素条，按百分比直接裁剪宽度，解决 TextureRect.KeepSize 锁死满格的问题
        _hpClip = new Control
        {
            Position = hpOrigin,
            Size = hpSize,
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        container.AddChild(_hpClip);

        var hpFill = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.StatusPanePath,
                compact ? new Rect2I(0, 36, 50, 4) : new Rect2I(0, 103, 128, 9), _uiScale),
            Size = hpSize,
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _hpClip.AddChild(hpFill);

        _hpText = new Label
        {
            Position = hpOrigin + (compact ? new Vector2(_uiScale, -1) : Vector2.Zero),
            Size = hpSize,
            HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _hpText.AddThemeFontSizeOverride("font_size", compact ? 3 * _uiScale : Math.Clamp(_uiScale * 4 + 3, 11, 17));
        _hpText.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.85f));
        _hpText.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _hpText.AddThemeConstantOverride("outline_size", 2);
        container.AddChild(_hpText);

        _expClip = new Control
        {
            Position = compact ? Vector2.Zero : new Vector2(30f * _uiScale, 30f * _uiScale),
            Size = new Vector2(128f * _uiScale, 7f * _uiScale),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        container.AddChild(_expClip);

        var expFill = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.StatusPanePath,
                compact ? new Rect2I(0, 44, 16, 1) : new Rect2I(0, 121, 128, 7), _uiScale),
            Size = new Vector2(128f * _uiScale, 7f * _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _expClip.AddChild(expFill);
        if (compact)
        {
            expFill.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            expFill.StretchMode = TextureRect.StretchModeEnum.Scale;
            expFill.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _expClip.Size = new Vector2(0, _uiScale);
        }

        _expText = new Label
        {
            Visible = !compact,
            Position = new Vector2(30f * _uiScale, 30f * _uiScale),
            Size = new Vector2(128f * _uiScale, 7f * _uiScale),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _expText.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 3 + 3, 10, 14));
        _expText.AddThemeColorOverride("font_color", new Color(1f, 1f, 0.67f, 0.85f));
        _expText.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _expText.AddThemeConstantOverride("outline_size", 2);
        container.AddChild(_expText);

        _levelText = new Label
        {
            Position = (compact ? new Vector2(21, 23) : new Vector2(0, 30)) * _uiScale,
            Size = compact ? new Vector2(12, 11) * _uiScale : new Vector2(30f * _uiScale, 24f),
            VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _levelText.AddThemeFontSizeOverride("font_size", Math.Clamp(_uiScale * 4 + 2, 10, 16));
        _levelText.AddThemeColorOverride("font_color", new Color(1f, 1f, 0.67f));
        container.AddChild(_levelText);

        // 原版 StatusPane 右上方凹槽：放放大清晰且易点选的 Buff 图标栏
        _buffIconsBox = new HBoxContainer
        {
            Position = compact ? new Vector2(31, 9) * _uiScale : new Vector2(31f * _uiScale + 2f, 2f * _uiScale + 1f),
            Size = (compact ? new Vector2(50, 8) : new Vector2(124, 14)) * _uiScale,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _buffIconsBox.AddThemeConstantOverride("separation", 5);
        container.AddChild(_buffIconsBox);

        // 原版 SPD StatusPane large 模式：CircleArc + BusyIndicator 位于状态栏右下角外侧 (bg.width + 1, bg.height - 9)
        _turnClock = new TurnClockIndicator(_uiScale)
        {
            Position = (compact ? new Vector2(1, 33) : new Vector2(161, 30)) * _uiScale
        };
        container.AddChild(_turnClock);

    }

    private void BuildBossBar(Control root)
    {
        _bossBarRoot = new Control
        {
            CustomMinimumSize = new Vector2(64f * _uiScale, 22f * _uiScale),
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _bossBarRoot.SetAnchorsPreset(LayoutPreset.TopWide);
        root.AddChild(_bossBarRoot);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.TopWide);
        center.OffsetTop = GamePlatform.IsAndroid ? 38f * _uiScale : 10f;
        _bossBarRoot.AddChild(center);

        var holder = new Control
        {
            CustomMinimumSize = new Vector2(64f * _uiScale, 16f * _uiScale),
            MouseFilter = MouseFilterEnum.Stop
        };
        center.AddChild(holder);

        var bg = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.BossHpPath, new Rect2I(0, 0, 64, 16), _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        holder.AddChild(bg);

        var skull = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.BossHpPath, new Rect2I(5, 18, 6, 6), _uiScale),
            Position = new Vector2(5f * _uiScale, 5f * _uiScale),
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        holder.AddChild(skull);

        _bossHpClip = new Control
        {
            Position = new Vector2(15f * _uiScale, 3f * _uiScale),
            Size = new Vector2(47f * _uiScale, 4f * _uiScale),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        holder.AddChild(_bossHpClip);

        var bossHpFill = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.BossHpPath, new Rect2I(15, 19, 47, 4), _uiScale),
            Size = new Vector2(47f * _uiScale, 4f * _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _bossHpClip.AddChild(bossHpFill);

        _bossHpText = new Label
        {
            Position = new Vector2(15f * _uiScale, 8f * _uiScale),
            Size = new Vector2(47f * _uiScale, 18f),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _bossHpText.AddThemeFontSizeOverride("font_size", 11);
        holder.AddChild(_bossHpText);
    }

    private void BuildMenuPane(Control root)
    {
        // 严格对齐原版 MenuPane.java：宽度 = 32*_uiScale 底板 + 左侧 10*_uiScale 楼层指示区 = 42*_uiScale
        float paneW = 32f * _uiScale;
        float depthColW = 10f * _uiScale;
        float totalW = depthColW + paneW;

        var anchorBox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        anchorBox.SetAnchorsPreset(LayoutPreset.TopRight);
        anchorBox.GrowHorizontal = GrowDirection.Begin;
        anchorBox.OffsetLeft = -(totalW + 8f);
        anchorBox.OffsetRight = -8f;
        anchorBox.OffsetTop = 8f;
        root.AddChild(anchorBox);

        var paneHolder = new Control
        {
            CustomMinimumSize = new Vector2(totalW, 16f * _uiScale),
            MouseFilter = MouseFilterEnum.Ignore
        };
        anchorBox.AddChild(paneHolder);

        // 右侧原版 menu_pane.png 32×16 底板精确放置
        var paneBg = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.MenuPanePath, new Rect2I(0, 0, 32, 16), _uiScale),
            Position = new Vector2(depthColW, 0f),
            Size = new Vector2(32f * _uiScale, 16f * _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Stop
        };
        paneHolder.AddChild(paneBg);

        _depthDisplay = new TextureButton
        {
            MouseDefaultCursorShape = CursorShape.PointingHand,
            Size = new Vector2(depthColW, 16f * _uiScale),
            MouseFilter = MouseFilterEnum.Stop
        };
        _depthDisplay.Pressed += OpenDepth;
        paneHolder.AddChild(_depthDisplay);

        _depthIcon = new TextureRect
        {
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _depthDisplay.AddChild(_depthIcon);

        _depthDisplay.Draw += () =>
        {
            var font = PixelBitmapFont.Instance;
            string depth = _session.Map.Depth.ToString();
            float scale = MathF.Max(1, MathF.Round(0.67f * _uiScale));
            float x = _depthIcon.Position.X + (_depthIcon.Size.X - font.MeasureWidth(depth) * scale) / 2;
            font.DrawText(_depthDisplay, depth, new Vector2(x, _depthIcon.Position.Y + _depthIcon.Size.Y),
                scale, Color.FromHtml("#CACFC2"));
        };

        // 原版 JournalButton：位于底板 (2, 2)，尺寸 13×11 放大 _uiScale
        _logBtn = new Button
        {
            Flat = true,
            Position = new Vector2(depthColW + 2f * _uiScale, 2f * _uiScale),
            Size = new Vector2(13f * _uiScale, 11f * _uiScale),
            MouseFilter = MouseFilterEnum.Stop
        };
        var logTex = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.MenuButtonPath, new Rect2I(2, 2, 13, 11), _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _logBtn.AddChild(logTex);
        _journalIcon = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.MenuButtonPath, new Rect2I(31, 0, 11, 6), _uiScale),
            Position = new Vector2(_uiScale, MathF.Round(2.5f * _uiScale)),
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _logBtn.AddChild(_journalIcon);
        for (int i = 0; i < _keyIcons.Length; i++)
        {
            _keyIcons[i] = new TextureRect
            {
                Visible = false,
                TextureFilter = TextureFilterEnum.Nearest,
                StretchMode = TextureRect.StretchModeEnum.Keep,
                MouseFilter = MouseFilterEnum.Ignore
            };
            _logBtn.AddChild(_keyIcons[i]);
        }
        _logBtn.Pressed += ToggleJournal;
        paneHolder.AddChild(_logBtn);

        // 原版 MenuButton：位于底板 (17, 2)，尺寸 12×11 放大 _uiScale
        _menuBtn = new Button
        {
            Flat = true,
            Position = new Vector2(depthColW + 17f * _uiScale, 2f * _uiScale),
            Size = new Vector2(12f * _uiScale, 11f * _uiScale),
            MouseFilter = MouseFilterEnum.Stop
        };
        var menuTex = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.MenuButtonPath, new Rect2I(17, 2, 12, 11), _uiScale),
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _menuBtn.AddChild(menuTex);
        _menuBtn.Pressed += TogglePauseMenu;
        paneHolder.AddChild(_menuBtn);

        var version = new Label
        {
            Text = _app.AppVersion,
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore
        };
        version.AddThemeFontSizeOverride("font_size", Math.Max(9, 3 * _uiScale));
        version.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.5f));
        anchorBox.AddChild(version);
        if (_session.IsDeveloperMode)
        {
            _developerBadge = new Label { HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
            _developerBadge.AddThemeColorOverride("font_color", Colors.Gold);
            _developerBadge.AddThemeConstantOverride("outline_size", 3);
            _developerBadge.AddThemeFontSizeOverride("font_size", Math.Clamp(5 * _uiScale, 13, 18));
            anchorBox.AddChild(_developerBadge);
        }
    }

    /// <summary>Android 底栏、侧边快捷栏和动作标签共用的整数像素倍率；桌面端等同界面倍率。</summary>
    private int ToolbarActionScale => GamePlatform.IsAndroid && _uiScale != 5 ? _uiScale + 1 : _uiScale;

    private void BuildBottomHud(Control root)
    {
        float toolbarBottom = 8f;
        int actionScale = ToolbarActionScale;
        float toolbarHeight = 26f * actionScale;
        float aboveToolbarOffset = -(toolbarBottom + toolbarHeight + (GamePlatform.IsAndroid ? 2 * _uiScale : 6));

        // 1. 左侧日志 + 右侧动作按钮独立锚定在工具栏上方，位置绝对固定，不随检视提示条增高或显隐偏移
        var aboveBar = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        aboveBar.SetAnchorsPreset(LayoutPreset.BottomWide);
        aboveBar.GrowVertical = GrowDirection.Begin;
        aboveBar.OffsetLeft = 10f;
        aboveBar.OffsetRight = -10f;
        aboveBar.OffsetTop = aboveToolbarOffset - 120f;
        aboveBar.OffsetBottom = aboveToolbarOffset;
        root.AddChild(aboveBar);

        _recentLogView = new PixelRichText
        {
            BaseFontSize = GamePlatform.IsAndroid ? Math.Max(18, 6 * _uiScale) : 16,
            SyncScrollState = false,
            ScrollFollowing = true,
            FitContent = true,
            ScrollActive = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkEnd,
            MouseFilter = MouseFilterEnum.Ignore
        };

        var contextHolder = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
        contextHolder.AddThemeConstantOverride("separation", 0);
        _lootTag = new ActionTag(contextHolder, _uiScale, new Color("185898"), OnContextButtonPressed);
        _attackTag = new ActionTag(contextHolder, _uiScale, new Color("c03838"), AttackIndicatedEnemy);
        _switchWeaponTag = new ActionTag(contextHolder, _uiScale, new Color("696969"), () =>
        {
            var inventory = _session.Hero.Inventory;
            if (CanUseTags() && inventory.Equipped(EquipmentSlot.Weapon) != null
                && inventory.Equipped(EquipmentSlot.SecondaryWeapon) != null && inventory.CanSwitchWeapon())
                ExecuteSimpleCommand(new SwitchWeaponCommand());
        });
        _aboveBar = aboveBar;
        _contextHolder = contextHolder;
        aboveBar.AddChild(_recentLogView);
        aboveBar.AddChild(contextHolder);
        if (GamePlatform.IsAndroid)
        {
            _recentLogView.AddThemeConstantOverride("line_separation", _uiScale);
            _recentLogView.AddThemeConstantOverride("outline_size", Math.Max(2, _uiScale / 2));
            _recentLogView.AddThemeColorOverride("font_outline_color", Colors.Black);
            float lastWidth = 0;
            _recentLogView.Resized += () =>
            {
                float width = _recentLogView.Size.X;
                if (Mathf.IsEqualApprox(width, lastWidth)) return;
                lastWidth = width;
                RefreshRecentLogs();
            };
        }

        // 2. 中央检视提示条独立浮动锚定在工具栏正上方
        var examineAnchor = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        examineAnchor.SetAnchorsPreset(LayoutPreset.BottomWide);
        examineAnchor.GrowVertical = GrowDirection.Begin;
        examineAnchor.OffsetLeft = 10f;
        examineAnchor.OffsetRight = -10f;
        examineAnchor.OffsetTop = aboveToolbarOffset - Math.Max(48, 15 * _uiScale + 12);
        examineAnchor.OffsetBottom = aboveToolbarOffset;
        root.AddChild(examineAnchor);
        _examineAnchor = examineAnchor;
        BuildExamineBanner(examineAnchor);
        if (GamePlatform.IsAndroid)
        {
            var banner = _examineBanner;
            var logs = _recentLogView;
            banner.VisibilityChanged += () => logs.Visible = !banner.Visible;
        }

        // 3. 底部 Toolbar 独立锚定在屏幕底边
        var toolbarRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        toolbarRow.SetAnchorsPreset(LayoutPreset.BottomWide);
        toolbarRow.GrowVertical = GrowDirection.Begin;
        toolbarRow.OffsetLeft = 10f;
        toolbarRow.OffsetRight = -10f;
        toolbarRow.OffsetTop = -(toolbarBottom + toolbarHeight);
        toolbarRow.OffsetBottom = -toolbarBottom;
        toolbarRow.AddThemeConstantOverride("separation", 0);
        root.AddChild(toolbarRow);
        _toolbarRow = toolbarRow;

        _waitBtn = CreateToolbarActionButton(
            bgRect: new Rect2I(24, 0, 20, 26),
            iconRect: new Rect2I(176, 0, 16, 16),
            uiScale: actionScale,
            onPressed: () =>
            {
                if (_waitBtnTriggeredLong)
                {
                    _waitBtnTriggeredLong = false;
                    return;
                }
                ShortWait();
            });
        _waitBtn.ButtonDown += () =>
        {
            _waitBtnHeld = true;
            _waitBtnHoldTime = 0;
            _waitBtnTriggeredLong = false;
        };
        _waitBtn.ButtonUp += () => _waitBtnHeld = false;
        toolbarRow.AddChild(_waitBtn);

        _searchBtn = CreateToolbarActionButton(
            bgRect: new Rect2I(44, 0, 20, 26),
            iconRect: new Rect2I(192, 0, 16, 16),
            uiScale: actionScale,
            onPressed: () =>
            {
                if (_searchBtnTriggeredLong)
                {
                    _searchBtnTriggeredLong = false;
                    return;
                }
                OnExamineOrSearchPressed();
            });
        _searchBtn.ButtonDown += () =>
        {
            _searchBtnHeld = true;
            _searchBtnHoldTime = 0;
            _searchBtnTriggeredLong = false;
        };
        _searchBtn.ButtonUp += () => _searchBtnHeld = false;
        toolbarRow.AddChild(_searchBtn);

        _exploreBtn = CreateToolbarIconButton(
            bgRect: new Rect2I(44, 0, 20, 26),
            iconId: UiIcon.Arrow,
            tooltip: _app.Text("ui.settings.input.action.auto_explore"),
            uiScale: actionScale,
            onPressed: () => _input.StartAutoExplore());
        toolbarRow.AddChild(_exploreBtn);

        if (GamePlatform.IsAndroid)
        {
            toolbarRow.AddSpacer(false).MouseFilter = MouseFilterEnum.Ignore;
            _slotStrip = new VBoxContainer();
            root.AddChild(_slotStrip);
        }
        else
        {
            _slotStrip = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            toolbarRow.AddChild(_slotStrip);
        }
        _slotStrip.LayoutDirection = LayoutDirectionEnum.Ltr;
        _slotStrip.MouseFilter = MouseFilterEnum.Ignore;
        _slotStrip.AddThemeConstantOverride("separation", 0);
        for (int i = 0; i < _quickSlots.Length; i++)
        {
            int slot = i;
            var qb = CreateToolbarSlotButton(ToolbarActionScale,
                onLeftClick: () => HandleQuickSlotLeftClick(_pageStart + slot),
                onRightClick: () => RebindQuickSlot(_pageStart + slot));
            _quickSlots[i] = qb;
            _slotStrip.AddChild(qb.Button);
        }
        _pageButton = CreatePageButton();
        _slotStrip.AddChild(_pageButton);
        if (GamePlatform.IsAndroid) root.Resized += LayoutToolbar;
        LayoutToolbar();

        _bagBtn = CreateToolbarActionButton(
            bgRect: new Rect2I(0, 0, 24, 26),
            iconRect: new Rect2I(160, 0, 16, 16),
            uiScale: actionScale,
            onPressed: ToggleInventory);
        toolbarRow.AddChild(_bagBtn);
    }

    private static Button CreateToolbarActionButton(Rect2I bgRect, Rect2I iconRect, int uiScale, Action onPressed)
    {
        var btn = new Button
        {
            CustomMinimumSize = new Vector2(bgRect.Size.X * uiScale, bgRect.Size.Y * uiScale),
            MouseFilter = MouseFilterEnum.Stop
        };
        ApplyTextureButtonStyles(btn, PixelUiFactory.ToolbarPath, bgRect, uiScale);
        btn.Pressed += onPressed;

        var icon = new TextureRect
        {
            Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.ToolbarPath, iconRect, uiScale),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        btn.AddChild(icon);
        return btn;
    }

    private static Button CreateToolbarIconButton(Rect2I bgRect, UiIcon iconId, string tooltip, int uiScale, Action onPressed)
    {
        var btn = new Button
        {
            CustomMinimumSize = new Vector2(bgRect.Size.X * uiScale, bgRect.Size.Y * uiScale),
            TooltipText = tooltip,
            MouseFilter = MouseFilterEnum.Stop
        };
        ApplyTextureButtonStyles(btn, PixelUiFactory.ToolbarPath, bgRect, uiScale);
        btn.Pressed += onPressed;

        var icon = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(iconId, uiScale),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        btn.AddChild(icon);
        return btn;
    }

    /// <summary>工具栏按组镜像，快捷格内部和键位保持原序。手机侧栏避开上方头像及下方操作区。</summary>
    private void LayoutToolbar()
    {
        bool flip = _app.Settings.FlipTags;
        _toolbarRow.LayoutDirection = flip ? LayoutDirectionEnum.Rtl : LayoutDirectionEnum.Ltr;
        _lootTag.Flip(flip);
        _attackTag.Flip(flip);
        _switchWeaponTag.Flip(flip);
        _aboveBar.OffsetLeft = flip ? 0 : 10;
        _aboveBar.OffsetRight = flip ? -10 : 0;
        _aboveBar.MoveChild(_contextHolder, flip ? 0 : 1);
        // 检视时日志隐藏，剩下的动作标签仍需贴住原来的一侧。
        _aboveBar.Alignment = flip ? BoxContainer.AlignmentMode.Begin : BoxContainer.AlignmentMode.End;
        if (!GamePlatform.IsAndroid)
        {
            _slotStrip.MoveChild(_pageButton, flip ? 0 : _quickSlots.Length);
            return;
        }

        // 左侧快捷栏会占用原回合指示器的位置，翻转后将它放在等级徽章右下方。
        _turnClock.Position = (flip ? new Vector2(35, 35) : new Vector2(1, 33)) * _uiScale;
        // 矮屏先为侧栏让出下方的背包位置，再按可用高度等比收缩，图标与命中区域一起变换。
        Vector2 view = _slotStrip.GetParent<Control>().Size;
        if (view.X <= 0 || view.Y <= 0) return;
        // 底栏、快捷栏、指示器共用 ToolbarActionScale，只有空间不够时快捷栏才等比收缩、指示器才按可用高度降级。
        int hudScale = ToolbarActionScale;
        float available = view.Y + _aboveBar.OffsetBottom - 36 * _uiScale - 6;
        int tagScale = Math.Clamp((int)(available / (3 * 24)), 1, hudScale);
        _lootTag.SetScale(tagScale);
        _attackTag.SetScale(tagScale);
        _switchWeaponTag.SetScale(tagScale);
        float top = (flip ? 35 : 28) * _uiScale;
        Vector2 size = new Vector2(22, 24 * _quickSlots.Length + 23) * hudScale;
        float factor = Math.Clamp((view.Y - top - 10) / size.Y, 0.1f, 1f);
        if (view.X < 84 * ToolbarActionScale + size.X * factor + 24)
            factor = Math.Clamp((view.Y + _toolbarRow.OffsetTop - top - 6) / size.Y, 0.1f, factor);
        float width = MathF.Ceiling(size.X * factor);
        _slotStrip.Size = size;
        _slotStrip.Scale = Vector2.One * factor;
        _slotStrip.Position = new Vector2(flip ? 8 : view.X - 8 - width, top);
        bool besideBag = top + size.Y * factor > view.Y + _toolbarRow.OffsetTop - 6;
        _toolbarRow.OffsetLeft = flip && besideBag ? width + 14 : 10;
        _toolbarRow.OffsetRight = !flip && besideBag ? -width - 14 : -10;
        // 侧栏未伸入日志和情境按钮所在的区域时，让日志使用整行。
        float logHeight = Math.Max(120, 3 * 24 * tagScale);
        float inset = top + size.Y * factor > view.Y + _aboveBar.OffsetBottom - logHeight ? width + 14 : 0;
        _aboveBar.OffsetLeft = flip ? inset : 10;
        _aboveBar.OffsetRight = flip ? -10 : -inset;
        float reserved = inset + 24 * tagScale + 6;
        _examineAnchor.OffsetLeft = flip ? reserved : 10;
        _examineAnchor.OffsetRight = flip ? -10 : -reserved;
    }

    /// <summary>使用工具栏的翻页专用切片，四个预览都落在切片内的 8×9 窗口中，与底栏共用同一倍率。</summary>
    /// <returns>整块响应点击的翻页按钮。</returns>
    private Button CreatePageButton()
    {
        int scale = ToolbarActionScale;
        var frame = new Rect2I(128, 0, 21, 23);
        var button = new Button
        {
            CustomMinimumSize = (Vector2)frame.Size * scale,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        ApplyTextureButtonStyles(button, PixelUiFactory.ToolbarPath, frame, scale);
        for (int i = 0; i < _slotPreview.Length; i++)
        {
            var icon = new ItemSpriteControl
            {
                Position = new Vector2(2 + 9 * (i % 2), 2 + 10 * (i / 2)) * scale,
                Size = new Vector2(8, 9) * scale,
                ScaleMode = ItemSpriteScaleMode.FitContainer,
                AllowSwing = false,
                AllowTwinkle = false
            };
            button.AddChild(icon);
            _slotPreview[i] = icon;
        }
        button.Pressed += () =>
        {
            _pageStart = OtherPageStart;
            _inventoryDialog.QuickSlotPageStart = _pageStart;
            RefreshHud();
        };
        return button;
    }

    /// <summary>预览沿用物品的已知外观，耗尽的绑定保留灰色占位。</summary>
    /// <param name="inventory">当前英雄的背包。</param>
    private void RefreshPagePreview(Inventory inventory)
    {
        int start = OtherPageStart;
        _pageButton.TooltipText = _app.Text("ui.hud.switch_quickslots",
            new Dictionary<string, object?> { ["page"] = start / Inventory.QuickSlotsPerPage + 1 });
        for (int i = 0; i < _slotPreview.Length; i++)
        {
            int index = start + i;
            var item = inventory.QuickSlots[index] is { } id ? inventory.Find(id) : null;
            if (item != null)
            {
                _slotPreview[i].BindItem(item);
            }
            else if (inventory.QuickSlotPlaceholders[index] is { } defId &&
                     _app.Data.Database.Items.TryGet(defId, out var def))
            {
                _slotPreview[i].BindPlainTexture(ResolvePlaceholderIcon(def), new Color(1, 1, 1, 0.29f), trim: true);
            }
            else
            {
                _slotPreview[i].Clear();
            }
        }
    }

    /// <summary>触摸复用鼠标左键事件。长按进入重绑后吞掉本次松手，避免使用原物品。</summary>
    /// <param name="uiScale">快捷格的像素倍率。</param>
    /// <param name="onLeftClick">短按使用或绑定。</param>
    /// <param name="onRightClick">长按或右键更换绑定。</param>
    /// <returns>快捷格及其角标和特效节点。</returns>
    private QuickSlotUi CreateToolbarSlotButton(int uiScale, Action onLeftClick, Action onRightClick)
    {
        var bgRect = new Rect2I(64, 0, 22, 24);
        var btnSize = new Vector2(bgRect.Size.X * uiScale, bgRect.Size.Y * uiScale);
        var btn = new Button
        {
            CustomMinimumSize = btnSize,
            MouseFilter = MouseFilterEnum.Stop
        };
        ApplyTextureButtonStyles(btn, PixelUiFactory.ToolbarPath, bgRect, uiScale);
        var hold = new Godot.Timer { OneShot = true, WaitTime = 0.45 };
        btn.AddChild(hold);
        bool consumed = false;
        btn.ButtonDown += () =>
        {
            consumed = false;
            hold.Start();
        };
        btn.ButtonUp += hold.Stop;
        btn.MouseExited += hold.Stop;
        hold.Timeout += () =>
        {
            if (!btn.ButtonPressed || _input.IsUiBlocking) return;
            consumed = true;
            onRightClick();
        };
        btn.Pressed += () =>
        {
            if (!consumed) onLeftClick();
        };
        btn.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
            {
                hold.Stop();
                consumed = true;
                onRightClick();
                btn.AcceptEvent();
            }
        };

        var itemSprite = new ItemSpriteControl
        {
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = Math.Max(1, uiScale),
            Padding = 3f * uiScale,
            Size = btnSize
        };
        btn.AddChild(itemSprite);

        // 对照 SPD Toolbar.QuickslotTool.slotMargins(2, 2, 2, 2)，严格按 1:1 UI 像素尺度绘制四角位图角标
        var badges = new ItemSlotBadgeOverlay(uiScale, marginLeft: 2, marginTop: 2, marginRight: 2, marginBottom: 2)
        {
            Position = Vector2.Zero,
            Size = btnSize
        };
        btn.AddChild(badges);

        return new QuickSlotUi
        {
            Button = btn,
            ItemSprite = itemSprite,
            Badges = badges
        };
    }

    private static void ApplyTextureButtonStyles(Button btn, string path, Rect2I rect, int scale)
    {
        btn.FocusMode = FocusModeEnum.None;
        var normal = new StyleBoxTexture
        {
            Texture = PixelUiFactory.GetScaledTexture(path, rect, scale),
            ModulateColor = Colors.White
        };
        var hover = new StyleBoxTexture
        {
            Texture = PixelUiFactory.GetScaledTexture(path, rect, scale),
            ModulateColor = Colors.White
        };
        var pressed = new StyleBoxTexture
        {
            Texture = PixelUiFactory.GetScaledTexture(path, rect, scale),
            ModulateColor = new Color(1.4f, 1.4f, 1.4f, 1f)
        };
        var disabled = new StyleBoxTexture
        {
            Texture = PixelUiFactory.GetScaledTexture(path, rect, scale),
            ModulateColor = new Color(0.72f, 0.72f, 0.72f, 0.8f)
        };
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("focus", hover);
        btn.AddThemeStyleboxOverride("pressed", pressed);
        btn.AddThemeStyleboxOverride("disabled", disabled);
    }

    private void BuildTransitionOverlay(CanvasLayer hudLayer)
    {
        _transitionFade = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0f),
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        hudLayer.AddChild(_transitionFade);
        PixelUiFactory.ConfigureFullscreenModal(_transitionFade);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _transitionFade.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _transitionLabel = new Label();
        _transitionLabel.AddThemeFontSizeOverride("font_size", 28);
        _transitionLabel.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.6f));
        center.AddChild(_transitionLabel);
    }

    private void OpenDepth()
    {
        if (_endOverlay.Visible) return;
        var feeling = _session.Map.Feeling;
        if (feeling == LevelFeeling.None) { ToggleJournal(); return; }
        CloseAllModalsExcept(_cellInfoDialog);
        _cellInfoDialog.OpenFeeling(feeling);
        UpdateBlockingState();
    }

    private void PlayFloorIntro(int depth, bool announceFeeling = true)
    {
        _bossEncounteredOnFloor = false;
        if (announceFeeling && _session.Map.Feeling != LevelFeeling.None)
            AppendLog($"[color=#FF8800]$feeling.{_session.Map.Feeling.ToString().ToLowerInvariant()}.desc[/color]");
        _transitionLabel.Text = _app.Text("ui.hud.floor", new Dictionary<string, object?>
        {
            ["region"] = _app.Text(_session.Region.NameKey),
            ["depth"] = depth
        });
        _transitionFade.Visible = true;
        _transitionFade.Color = new Color(0f, 0f, 0f, 0.92f);
        _transitionLabel.Modulate = Colors.White;

        var tween = CreateTween();
        tween.TweenInterval(0.28);
        tween.TweenProperty(_transitionFade, "color:a", 0f, 0.45);
        tween.Parallel().TweenProperty(_transitionLabel, "modulate:a", 0f, 0.45);
        tween.TweenCallback(Callable.From(() => _transitionFade.Visible = false));
    }

    private void BuildOverlays()
    {
        _modalLayer = new CanvasLayer { Name = "ModalLayer", Layer = 10 };
        AddChild(_modalLayer);

        // 原版 AlchemyPotDialog（挂在 Journal/Inventory 之前，以便选物和配方手册可叠在其上方）
        _alchemyPotDialog = new AlchemyPotDialog();
        _alchemyPotDialog.Closed += UpdateBlockingState;
        _alchemyPotDialog.ActionExecuted += () =>
        {
            _renderer.RefreshDynamicState();
            RefreshHud();
        };
        _alchemyPotDialog.ItemPickRequested += (title, filter, onPicked) =>
        {
            _inventoryDialog.OpenForItemSelect(_session, title, filter, onPicked);
            UpdateBlockingState();
        };
        _modalLayer.AddChild(_alchemyPotDialog);

        // 原版 JournalDialog
        _journalDialog = new JournalDialog();
        _journalDialog.Closed += UpdateBlockingState;
        _modalLayer.AddChild(_journalDialog);

        // 原版 RankingsDialog
        _rankingsDialog = new RankingsDialog();
        _rankingsDialog.Closed += UpdateBlockingState;
        _modalLayer.AddChild(_rankingsDialog);

        // 原版 HeroInfoDialog (WndHero)
        _heroInfoDialog = new HeroInfoDialog();
        _heroInfoDialog.Closed += UpdateBlockingState;
        _heroInfoDialog.BuffSelected += OpenBuffInfo;
        _modalLayer.AddChild(_heroInfoDialog);

        // 原版 BuffInfoDialog (WndInfoBuff)
        _buffInfoDialog = new BuffInfoDialog();
        _buffInfoDialog.Closed += UpdateBlockingState;
        _modalLayer.AddChild(_buffInfoDialog);

        // 原版 InventoryDialog (WndBag + WndUseItem)
        _inventoryDialog = new InventoryDialog { QuickSlotPageStart = _pageStart };
        _inventoryDialog.Closed += UpdateBlockingState;
        _inventoryDialog.StatusMessage += AppendLog;
        _inventoryDialog.TargetingRequested += BeginTargeting;
        _inventoryDialog.DeveloperToolRequested += UseDeveloperTool;
        _inventoryDialog.DeveloperSelectionRequested += OpenDeveloperSelection;
        _inventoryDialog.ActionExecuted += () =>
        {
            if (!_renderer.IsHeroAnimating && _session.HasPendingWorldTurns)
                CompletePendingWorldTurnsIfReady();
            else
            {
                _renderer.RefreshDynamicState();
                RefreshHud();
            }
        };
        _modalLayer.AddChild(_inventoryDialog);

        // 严格复刻原版 WndGame.java：无标题，宽度 120*_uiScale，RedButton + 图文整体居中，点击蒙层或 Esc 关闭
        _pauseOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f), Visible = false, Theme = ThemeFactory.GetDefaultTheme() };
        _modalLayer.AddChild(_pauseOverlay);
        PixelUiFactory.BindBackdropDismiss(_pauseOverlay, TogglePauseMenu);
        PixelUiFactory.ConfigureFullscreenModal(_pauseOverlay);

        var pCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _pauseOverlay.AddChild(pCenter);
        pCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var pCard = new PanelContainer
        {
            CustomMinimumSize = new Vector2(120f * _uiScale, 0f)
        };
        pCard.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, Math.Clamp(_uiScale, 2, 3), Colors.White, 10, 10));
        pCenter.AddChild(pCard);

        _pauseButtonsBox = new VBoxContainer();
        _pauseButtonsBox.AddThemeConstantOverride("separation", Math.Max(4, 2 * _uiScale));
        pCard.AddChild(_pauseButtonsBox);
        RebuildPauseMenuButtons();

        // 原版 SettingsDialog (WndSettings) 必须挂在暂停菜单之后以确保置顶
        _settingsDialog = new SettingsDialog();
        _settingsDialog.Closed += UpdateBlockingState;
        _settingsDialog.DataReloaded += RefreshHud;
        _modalLayer.AddChild(_settingsDialog);

        // 原版 WndInfo* 放大镜检视弹窗
        _cellInfoDialog = new CellInfoDialog();
        _cellInfoDialog.Closed += () => _renderer.HighlightGates([]);
        _cellInfoDialog.Closed += UpdateBlockingState;
        _modalLayer.AddChild(_cellInfoDialog);

        // 通关 / 死亡横幅结算弹窗
        _endOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.72f), Visible = false, Theme = ThemeFactory.GetDefaultTheme() };
        _modalLayer.AddChild(_endOverlay);
        PixelUiFactory.ConfigureFullscreenModal(_endOverlay);

        var eCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _endOverlay.AddChild(eCenter);
        eCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var eCard = new PanelContainer { CustomMinimumSize = new Vector2(480f, 300f) };
        eCard.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, _uiScale));
        eCenter.AddChild(eCard);

        var eBox = new VBoxContainer();
        eBox.AddThemeConstantOverride("separation", 12);
        eCard.AddChild(eBox);

        _endBanner = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        eBox.AddChild(_endBanner);

        _endTitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _endTitle.AddThemeFontSizeOverride("font_size", 22);
        _endTitle.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        eBox.AddChild(_endTitle);

        _endDesc = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        eBox.AddChild(_endDesc);

        var endBtnRow = new HBoxContainer();
        endBtnRow.AddThemeConstantOverride("separation", 10);
        eBox.AddChild(endBtnRow);

        int endIconScale = Math.Clamp(_uiScale, 2, 3);
        _endRankingsBtn = new Button
        {
            Icon = PixelUiFactory.GetIcon(UiIcon.Rankings, endIconScale),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        PixelUiFactory.ApplyButtonChrome(_endRankingsBtn, ChromeType.GreyButton, _uiScale);
        _endRankingsBtn.Pressed += () =>
        {
            _rankingsDialog.Open();
            UpdateBlockingState();
        };
        endBtnRow.AddChild(_endRankingsBtn);

        _endMenuBtn = new Button
        {
            Icon = PixelUiFactory.GetIcon(UiIcon.Exit, endIconScale),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        PixelUiFactory.ApplyButtonChrome(_endMenuBtn, ChromeType.RedButton, _uiScale);
        _endMenuBtn.Pressed += ReturnToMainMenu;
        endBtnRow.AddChild(_endMenuBtn);
    }

    private void BindSessionEvents()
    {
        _subscriptions.Add(_session.GameplayEvents.Subscribe<FloorChangedEvent>(e => PlayFloorIntro(e.Depth, e.FirstVisit), priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<SearchPerformedEvent>(ev =>
        {
            if (ev.DiscoveredCells.Count > 0) AppendLog("$ui.search.noticed");
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.PresentationEvents.Subscribe<GameMessageEvent>(AppendGameMessage));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<CombatEvent>(e =>
        {
            if (e.AttackerId == _session.Hero.Id) _attackTargetId = e.TargetId;
            AppendLog($"${e.MessageKey}", new
            {
                attacker = ResolveActorNameSource(e.AttackerId),
                target = ResolveActorNameSource(e.TargetId),
                damage = e.Damage
            });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<BossChargeEvent>(e => AppendLog($"${e.MessageKey}"), priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<LevelUpEvent>(e => AppendLog("$log.level", new { level = e.Level }), priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<RegionClearedEvent>(_ => AppendLog("$log.cleared"), priority: EventPriority.Presentation));
        _subscriptions.Add(_session.PresentationEvents.Subscribe<AlchemyPotOpenedEvent>(_ => CallDeferred(nameof(OpenAlchemyPotModal))));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<ItemIdentifiedEvent>(e =>
        {
            if (_app.Data.Database.Items.TryGet(e.DefId, out var def))
                AppendLog("$log.identified", new { item = $"${def.NameKey}" });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<AlchemyCraftedEvent>(e =>
        {
            if (_app.Data.Database.Items.TryGet(e.OutputItemId, out var def))
                AppendLog("$log.alchemy_crafted", new { item = $"${ItemDisplayHelper.RunNameKey(_app, def, _session.IdentificationState)}", count = e.OutputCount });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<ItemEnergizedEvent>(e =>
        {
            if (_app.Data.Database.Items.TryGet(e.ItemDefId, out var def))
                AppendLog("$log.alchemy_energized", new { item = $"${ItemDisplayHelper.RunNameKey(_app, def, _session.IdentificationState)}", energy = e.EnergyGained });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<EnchantmentTriggeredEvent>(e =>
        {
            if (_app.Data.Database.Enchantments.TryGet(e.EnchantmentId, out var ench))
                AppendLog("$log.enchant_triggered", new { enchant = $"${ench.NameKey}" });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(_session.GameplayEvents.Subscribe<GameStateChangedEvent>(_ => CallDeferred(nameof(ShowEndStateIfFinished)), priority: EventPriority.Presentation));
    }

    private void OpenAlchemyPotModal()
    {
        if (_endOverlay.Visible || _session.State != SessionState.Playing) return;
        CloseAllModalsExcept(_alchemyPotDialog);
        _alchemyPotDialog.Open(_session);
        UpdateBlockingState();
    }

    /// <summary>脚本也会发布原文或已插值的消息，仅为可查到的翻译键添加引用前缀。</summary>
    private void AppendGameMessage(GameMessageEvent message)
    {
        string source = message.MessageKey;
        AppendLog(_app.Text(source) == source ? source : $"${source}");
    }

    /// <summary>记录事件发生时的名字键，角色离场后仍能按当前语言回放日志。</summary>
    private string ResolveActorNameSource(string actorId)
    {
        if (actorId == _session.Hero.Id) return $"${_session.Hero.Def.NameKey}";
        var mob = _session.Mobs.FirstOrDefault(m => m.Id == actorId);
        return mob != null ? $"${mob.Def.NameKey}" : GameApp.EscapeRichTextLiteral(actorId);
    }

    /// <summary>历史记录与 HUD 共用模板和参数，分别限制保留条数。</summary>
    private void AppendLog(string source, object? args = null)
    {
        _logHistory.Add((source, args));
        if (_logHistory.Count > 60) _logHistory.RemoveAt(0);
        RefreshRecentLogs();
        if (_journalDialog.Visible) _journalDialog.Refresh();
    }

    /// <summary>手机按换行后的实际行数从底部保留最近三行，最新一条始终完整显示。</summary>
    private void RefreshRecentLogs()
    {
        int count = Math.Min(_logHistory.Count, GamePlatform.IsAndroid ? 3 : MaxRecentLogs);
        _recentLogView.SetRichTextLines(_logHistory.TakeLast(count));
        if (!GamePlatform.IsAndroid || _recentLogView.Size.X <= 0) return;
        while (count > 1 && _recentLogView.GetLineCount() > 3)
            _recentLogView.SetRichTextLines(_logHistory.TakeLast(--count));
    }

    private void RefreshAvatar()
    {
        var hero = _session.Hero;
        if (_lastAvatarTier == hero.ArmorTier) return;
        _lastAvatarTier = hero.ArmorTier;
        _avatarRect.Texture = PixelUiFactory.GetHeroAvatar(PixelUiFactory.ResolveHeroSheet(hero.Def.Id), _lastAvatarTier, _uiScale);
    }

    private void RefreshHud()
    {
        RefreshAvatar();
        var hero = _session.Hero;

        // 1. 左上 StatusPane
        float hpRatio = Math.Clamp(hero.Hp / MathF.Max(1f, hero.MaxHp), 0f, 1f);
        bool compact = GamePlatform.IsAndroid;
        _hpClip.Size = new Vector2(MathF.Round((compact ? 50 : 128) * _uiScale * hpRatio), _hpClip.Size.Y);
        _hpText.Text = $"{hero.Hp}/{hero.MaxHp}";
        _lowHpWarnPulse = hero.IsAlive && hpRatio < 0.34f;

        float xpMax = MathF.Max(1f, hero.ExperienceToNextLevel);
        float xpRatio = Math.Clamp(hero.Experience / xpMax, 0f, 1f);
        if (compact) _expClip.SetAnchor(Side.Right, xpRatio, true);
        else _expClip.Size = new Vector2(MathF.Round(128f * _uiScale * xpRatio), 7f * _uiScale);
        _expText.Text = $"{hero.Experience}/{hero.ExperienceToNextLevel}";

        _levelText.Text = compact ? hero.Level.ToString() : $"lv. {hero.Level}";

        foreach (Node child in _buffIconsBox.GetChildren()) child.QueueFree();
        int buffIconScale = compact ? _uiScale : Math.Max(2, _uiScale + 1);
        foreach (var buff in hero.Buffs)
        {
            if (PixelUiFactory.GetBuffIcon(buff, large: false, scale: buffIconScale) is not { } tex)
                continue;
            var capturedBuff = buff;
            var buffBtn = new TextureButton
            {
                TextureNormal = tex,
                CustomMinimumSize = tex.GetSize(),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                StretchMode = TextureButton.StretchModeEnum.Keep,
                TextureFilter = TextureFilterEnum.Nearest,
                TooltipText = _app.Text(buff.Def.NameKey),
                MouseFilter = MouseFilterEnum.Stop
            };
            buffBtn.Pressed += () => OpenBuffInfo(capturedBuff);
            _buffIconsBox.AddChild(buffBtn);
        }

        // 2. 右上 MenuPane 与顶部按钮 Keybinding Tooltip
        var feeling = _session.Map.Feeling;
        _depthIcon.Texture = PixelUiFactory.GetIcon(UiIcon.Depth + (int)feeling, _uiScale);
        _depthIcon.Size = _depthIcon.Texture?.GetSize() ?? Vector2.Zero;
        _depthIcon.Position = new Vector2(Mathf.Floor((_depthDisplay.Size.X - _depthIcon.Size.X) / 2), _uiScale);
        _depthDisplay.QueueRedraw();
        _depthDisplay.TooltipText = feeling == LevelFeeling.None ? "" :
            _app.Text($"feeling.{feeling.ToString().ToLowerInvariant()}.desc");
        if (!_renderer.IsOpeningChest) RefreshKeyIcons();
        if (_developerBadge != null)
            _developerBadge.Text = _app.Text(_session.IsInvincible ? "dev.badge_safe" : "dev.badge");
        _avatarBtn.TooltipText = FormatActionTooltip(_app.Text("ui.hero_info.tab_stats"), "hero_info");
        _logBtn.TooltipText = FormatActionTooltip(_app.Text("ui.hud.log_toggle"), "journal");
        _menuBtn.TooltipText = FormatActionTooltip(_app.Text("ui.hud.menu"), "open_menu");

        // 3. 顶部居中 BossHealthBar
        var activeBoss = _session.Mobs.FirstOrDefault(m =>
            m.IsAlive && (m.Def.Tags.Contains(DefTags.Boss, StringComparer.OrdinalIgnoreCase)
                          || m.Components.EffectiveComponents.ContainsKey(ComponentIds.BossMarker)
                          || m.IsCharging));
        if (activeBoss != null && (_bossEncounteredOnFloor || hero.FieldOfView.Contains(activeBoss.Position) || activeBoss.Hp < activeBoss.MaxHp))
        {
            _bossEncounteredOnFloor = true;
            _bossBarRoot.Visible = true;
            float bRatio = Math.Clamp(activeBoss.Hp / MathF.Max(1f, activeBoss.MaxHp), 0f, 1f);
            _bossHpClip.Size = new Vector2(MathF.Round(47f * _uiScale * bRatio), 4f * _uiScale);
            _bossHpText.Text = $"{_app.Text(activeBoss.Def.NameKey)} {activeBoss.Hp}/{activeBoss.MaxHp}";
        }
        else
        {
            _bossBarRoot.Visible = false;
        }

        // 4. 底部 Toolbar 真实物品图标与动态键位悬停提示（无绑定时不展示括号）
        _waitBtn.TooltipText = FormatActionTooltip(_app.Text("ui.wait"), "wait");
        _searchBtn.TooltipText = FormatActionTooltip(_app.Text("ui.search"), "search");
        _exploreBtn.TooltipText = FormatActionTooltip(_app.Text("ui.settings.input.action.auto_explore"), "auto_explore");
        _bagBtn.TooltipText = FormatActionTooltip(_app.Text("ui.inventory"), "open_inventory");

        int heroStrength = (int)hero.Stats.GetFinal(BaseStatIds.Strength);
        RefreshPagePreview(hero.Inventory);
        for (int i = 0; i < _quickSlots.Length; i++)
        {
            int index = _pageStart + i;
            string slotAction = $"quickslot_{i + 1}";
            var slotUi = _quickSlots[i];

            string? itemId = hero.Inventory.QuickSlots[index];
            var item = itemId != null ? hero.Inventory.Find(itemId) : null;
            if (item != null)
            {
                slotUi.ItemSprite.BindItem(item);

                bool isEq = hero.Inventory.EquippedSlotOf(item) != null;
                BadgeEntry? topLeftBadge = null;
                if (ItemDisplayHelper.BuildSlotStatusBadge(item, isEq, out var statusColor) is { } statusText)
                    topLeftBadge = new BadgeEntry(statusText, statusColor);

                // 左下：数量；右上：力量需求；右下：强化等级
                BadgeEntry? qtyBadge = item.Quantity > 1
                    ? new BadgeEntry(item.Quantity.ToString(), new Color(0.96f, 0.96f, 0.92f))
                    : null;

                BadgeEntry? strengthBadge = null;
                bool showCorner = !ItemDisplayHelper.IsHidden(item.Def, item.IsIdentified);
                Texture2D? cornerTex = showCorner ? ItemDisplayHelper.ResolveCornerIconTexture(item.Def.Id) : null;
                if (cornerTex != null)
                {
                    slotUi.Badges.SetTopRightIcon(cornerTex);
                }
                else
                {
                    slotUi.Badges.SetTopRightIcon(null);
                    if (item.Def.StrengthRequirement > 0)
                    {
                        int req = item.Def.StrengthRequirement;
                        Color strColor = heroStrength >= req ? new Color(0.95f, 0.96f, 1f) : new Color(1f, 0.27f, 0.27f);
                        strengthBadge = new BadgeEntry($":{req}", strColor);
                    }
                }

                BadgeEntry? levelBadge = null;
                if (item.UpgradeLevel != 0)
                {
                    string lvlText = item.UpgradeLevel > 0 ? $"+{item.UpgradeLevel}" : item.UpgradeLevel.ToString();
                    Color lvlColor = item.UpgradeLevel > 0 ? new Color(0.27f, 1f, 0.27f) : new Color(1f, 0.27f, 0.27f);
                    levelBadge = new BadgeEntry(lvlText, lvlColor);
                }

                slotUi.Badges.SetBadges(topLeftBadge, strengthBadge, qtyBadge, levelBadge);
                slotUi.Button.TooltipText = FormatActionTooltip(ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: false), slotAction);
            }
            else if (hero.Inventory.QuickSlotPlaceholders[index] is { } placeholderDefId
                     && _app.Data.Database.Items.TryGet(placeholderDefId, out var placeholderDef))
            {
                var greyTint = new Color(0.55f, 0.55f, 0.55f, 0.45f);
                slotUi.ItemSprite.BindPlainTexture(ResolvePlaceholderIcon(placeholderDef), greyTint, trim: true);
                slotUi.Badges.Clear();
                bool showCorner = !ItemDisplayHelper.IsHidden(placeholderDef,
                    placeholderDef.Identified || _session.IdentificationState.IsTypeIdentified(placeholderDef.Id));
                Texture2D? cornerTex = showCorner ? ItemDisplayHelper.ResolveCornerIconTexture(placeholderDef.Id) : null;
                slotUi.Badges.SetTopRightIcon(cornerTex, greyTint);
                string defName = _app.Text(ItemDisplayHelper.RunNameKey(_app, placeholderDef, _session.IdentificationState));
                slotUi.Button.TooltipText = FormatActionTooltip(defName, slotAction);
            }
            else
            {
                slotUi.ItemSprite.Clear();
                slotUi.Badges.Clear();
                slotUi.Button.TooltipText = FormatActionTooltip(
                    _app.Text("ui.hud.slot_empty", new Dictionary<string, object?> { ["index"] = index + 1 }),
                    slotAction);
            }
        }

        RefreshActionTags();

        // 6. 弹窗本地化刷新
        if (_pauseOverlay.Visible) RebuildPauseMenuButtons();
        if (!_input.IsTargetMode)
            _examineLabel.Text = _app.Text("ui.examine.prompt");
        _endRankingsBtn.Text = _app.Text("ui.menu.rankings");
        _endMenuBtn.Text = _app.Text("ui.pause.main_menu");

        if (_heroInfoDialog.Visible) _heroInfoDialog.Refresh();
        if (_journalDialog.Visible) _journalDialog.Refresh();
        if (_rankingsDialog.Visible) _rankingsDialog.Refresh();
        if (_inventoryDialog.Visible) _inventoryDialog.Refresh();
        if (_alchemyPotDialog.Visible) _alchemyPotDialog.Refresh();
    }

    private string FormatActionTooltip(string baseText, string actionId)
    {
        var keys = _app.Settings.KeyBindings.GetKeys(actionId);
        var formatted = keys
            .Where(k => k != 0)
            .Select(k => KeyBindingsConfig.FormatKeyName((Key)k))
            .Where(name => !string.IsNullOrEmpty(name))
            .ToArray();
        return formatted.Length > 0 ? $"{baseText}（{string.Join(" / ", formatted)}）" : baseText;
    }

    private void CloseAllModalsExcept(Control? keep = null)
    {
        if (_developerDialog != null) CloseDeveloperDialog();
        if (keep != _journalDialog) _journalDialog.Close();
        if (keep != _rankingsDialog) _rankingsDialog.Close();
        if (keep != _heroInfoDialog) _heroInfoDialog.Close();
        if (keep != _buffInfoDialog) _buffInfoDialog.Close();
        if (keep != _inventoryDialog) _inventoryDialog.Close();
        if (keep != _alchemyPotDialog) _alchemyPotDialog.Close();
        if (keep != _settingsDialog) _settingsDialog.Close();
        if (keep != _cellInfoDialog) _cellInfoDialog.Close();
        if (keep != _pauseOverlay) _pauseOverlay.Visible = false;
        CancelCellSelection();
    }

    private void OpenHeroInfo(int tab = 0)
    {
        if (_endOverlay.Visible) return;
        if (_heroInfoDialog.Visible) _heroInfoDialog.Close();
        else
        {
            CloseAllModalsExcept(_heroInfoDialog);
            _heroInfoDialog.Open(_session, tab);
        }
        UpdateBlockingState();
    }

    private void OpenBuffInfo(Buff buff)
    {
        if (_endOverlay.Visible) return;
        _buffInfoDialog.Open(buff);
        UpdateBlockingState();
    }

    /// <summary>沿用日志按钮的 11×9 区域。浅层遗留钥匙合并为黑色，超出六把时优先缩减同类数量最多的一组。</summary>
    private void RefreshKeyIcons()
    {
        var map = _session.Map;
        int[] counts = [_session.HasEarlierKeys ? 1 : 0, map.SkeletonKeys, map.CrystalKeys, map.GoldenKeys, map.IronKeys];
        int total = counts.Sum();
        while (total > _keyIcons.Length)
        {
            int most = 1;
            for (int i = 2; i < counts.Length; i++)
                if (counts[i] >= counts[most]) most = i;
            counts[most]--;
            total--;
        }
        _journalIcon.Visible = total == 0;
        bool compact = total > 3;
        int slot = 0;
        for (int type = 0; type < counts.Length; type++)
            for (int i = 0; i < counts[type]; i++, slot++)
            {
                var icon = _keyIcons[slot];
                icon.Texture = PixelUiFactory.GetScaledTexture(PixelUiFactory.MenuButtonPath,
                    new Rect2I(43 + 3 * type, compact ? 8 : 0, 3, compact ? 4 : 7), _uiScale);
                int x = 1 + (compact ? 0 : 2 * (3 - total)) + slot % 3 * 4;
                int y = compact ? 1 + slot / 3 * 5 : 2;
                icon.Position = new Vector2(x, y) * _uiScale;
                icon.Visible = true;
            }
        while (slot < _keyIcons.Length) _keyIcons[slot++].Visible = false;
    }

    private void ToggleJournal()
    {
        if (_endOverlay.Visible) return;
        if (_journalDialog.Visible) _journalDialog.Close();
        else
        {
            CloseAllModalsExcept(_journalDialog);
            _journalDialog.Open(_session, _logHistory);
        }
        UpdateBlockingState();
    }

    /// <summary>地牢操作被弹窗拦截时，仍允许用原快捷键关闭对应窗口。</summary>
    /// <param name="ev">未被弹窗内控件处理的键盘事件。</param>
    public override void _UnhandledInput(InputEvent ev)
    {
        if (ev is not InputEventKey { Pressed: true, Echo: false } || !_input.IsUiBlocking) return;
        var keys = _app.Settings.KeyBindings;
        if (_inventoryDialog.Visible && keys.IsActionPressed(ev, "open_inventory")) ToggleInventory();
        else if (_journalDialog.Visible && keys.IsActionPressed(ev, "journal")) ToggleJournal();
        else if (_heroInfoDialog.Visible && keys.IsActionPressed(ev, "hero_info")) OpenHeroInfo();
        else return;
        GetViewport().SetInputAsHandled();
    }

    private Texture2D? ResolvePlaceholderIcon(ItemDef def) =>
        ItemDisplayHelper.ResolveDefIcon(_app, def, _session.IdentificationState.ResolveIconKey(def));

    private void HandleQuickSlotLeftClick(int index)
    {
        if ((uint)index >= Inventory.QuickSlotCount || _session.State != SessionState.Playing) return;
        string? itemId = _session.Hero.Inventory.QuickSlots[index];
        if (itemId == null || _session.Hero.Inventory.Find(itemId) == null)
        {
            // 若已有耗尽占位，保持灰态等待补货；右键可覆盖重绑；空槽左键直接弹背包绑定
            if (_session.Hero.Inventory.QuickSlotPlaceholders[index] != null)
                return;
            RebindQuickSlot(index);
            return;
        }
        TriggerQuickSlot(index);
    }

    private void RebindQuickSlot(int index)
    {
        if ((uint)index >= Inventory.QuickSlotCount || _session.State != SessionState.Playing) return;
        CloseAllModalsExcept(_inventoryDialog);
        _inventoryDialog.OpenForQuickSlot(_session, index);
        UpdateBlockingState();
    }

    private void TriggerQuickSlot(int index)
    {
        if ((uint)index >= Inventory.QuickSlotCount || _session.State != SessionState.Playing) return;
        string? itemId = _session.Hero.Inventory.QuickSlots[index];
        if (itemId == null || _session.Hero.Inventory.Find(itemId) is not { } item) return;

        if (item.Def.IsDeveloper)
        {
            UseDeveloperTool(item);
            return;
        }
        string? action = item.Def.DefaultAction?.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(action)) return;

        switch (action)
        {
            case ItemActions.Shoot:
                if (_session.Hero.Inventory.EquippedSlotOf(item) == null)
                    ExecuteSimpleCommand(new EquipItemCommand(item.Id));
                else if (item.Charges <= 0)
                    ExecuteSimpleCommand(new ReloadGunCommand(item.Id));
                else
                    BeginTargeting(item, TargetingActionKind.ShootGun);
                return;

            case ItemActions.Zap:
                if (item.Charges > 0)
                    BeginTargeting(item, TargetingActionKind.ZapWand);
                return;

            case ItemActions.Activate:
                if (_session.Hero.Inventory.EquippedSlotOf(item) == null)
                    ExecuteSimpleCommand(new EquipItemCommand(item.Id));
                else if (item.Def.Components.ContainsKey(ComponentIds.ChainsPull))
                    BeginTargeting(item, TargetingActionKind.ActivateArtifact);
                else
                    ExecuteSimpleCommand(new ActivateArtifactCommand(item.Id));
                return;

            case ItemActions.Throw:
                if (_session.Hero.Inventory.CanThrow(item)) BeginTargeting(item, TargetingActionKind.ThrowItem);
                return;
        }

        if (item.Def.TargetFilter != null)
        {
            CloseAllModalsExcept(_inventoryDialog);
            _inventoryDialog.OpenForItemTarget(_session, item);
            UpdateBlockingState();
            return;
        }

        if (_renderer.IsVisualTimelineBusy || _session.HasPendingWorldTurns) return;
        if (SubmitHeroAction(new UseItemCommand(item.Id)))
            return;
        if (item.Def.Components.Keys.Any(k => k is not (ComponentIds.ItemStats or ComponentIds.Bag or ComponentIds.ThrowDamage)))
        {
            CloseAllModalsExcept(_inventoryDialog);
            _inventoryDialog.OpenForItemTarget(_session, item);
            UpdateBlockingState();
        }
        else if (_session.Hero.Inventory.CanThrow(item) && (item.Def.Components.ContainsKey(ComponentIds.ThrowDamage) || item.Def.Components.ContainsKey(ComponentIds.ShatterBlob) || item.Def.Components.ContainsKey(ComponentIds.SeedGas)))
        {
            BeginTargeting(item, TargetingActionKind.ThrowItem);
        }
    }

    private bool CanUseTags() => _session.State == SessionState.Playing && _session.Hero.IsAlive
        && !_input.IsUiBlocking && !_input.IsTargetMode && !_input.IsExamineMode
        && !_session.HasPendingWorldTurns && !_renderer.IsVisualTimelineBusy;

    /// <summary>保留上次攻击目标，失效后从视野内可近战的敌人中随机选取，不消耗地牢随机序列。</summary>
    private void RefreshActionTags()
    {
        var hero = _session.Hero;
        var map = _session.Map;
        if (!hero.IsAlive || _session.State != SessionState.Playing)
        {
            _switchWeaponTag.Hide();
            _attackTag.Hide();
            _lootTag.Hide();
            return;
        }

        _switchWeaponTag.ShowWeapons(_app, hero.Inventory);
        var candidates = _session.Mobs.Where(_session.CanHeroAttack).ToArray();
        var target = candidates.FirstOrDefault(m => m.Id == _attackTargetId);
        if (target == null && candidates.Length > 0)
            target = candidates[Random.Shared.Next(candidates.Length)];
        _attackTargetId = target?.Id;
        if (target == null) _attackTag.Hide(0.75);
        else _attackTag.Show(target.Id, InfoSprites.Mob(_app, target.Def), _app.Text(target.Def.NameKey));

        var ground = map.GroundItems.FirstOrDefault(i => i.Position == hero.Position);
        if (ground != null)
        {
            var item = _session.GroundItem(ground.ItemInstanceId);
            string title = _app.Text("ui.hud.pickup_item", new Dictionary<string, object?>
            {
                ["item"] = ItemDisplayHelper.ResolveDisplayName(_app, item, includeCount: false)
            });
            _lootTag.ShowItem(item, FormatActionTooltip(title, "pickup"));
            return;
        }

        bool down = hero.Position == map.ExitPos && (!map.IsExitLocked || map.SkeletonKeys > 0);
        bool up = hero.Position == map.EntrancePos && _session.CanAscend;
        if (!down && !up)
        {
            _lootTag.Hide();
            return;
        }
        string action = !down ? "ui.ascend" : map.IsExitLocked ? "ui.room.unlock_exit" : "ui.descend";
        var tile = down ? HelveticRolls.Core.World.TerrainType.Exit : HelveticRolls.Core.World.TerrainType.Entrance;
        _lootTag.Show(action, InfoSprites.Terrain(_app, tile, map.IsExitLocked), FormatActionTooltip(_app.Text(action), "pickup"));
    }

    /// <summary>点击时按身份重新校验，避免攻击已经移走或被替换的目标。</summary>
    private void AttackIndicatedEnemy()
    {
        if (!CanUseTags()) return;
        var mob = _session.Mobs.FirstOrDefault(m => m.Id == _attackTargetId);
        if (mob != null && _session.CanHeroAttack(mob))
            SubmitHeroAction(new MeleeAttackCommand(mob.Position));
    }

    private void OnContextButtonPressed()
    {
        if (CanUseTags()) _input.TriggerInteractSelfOrStairs();
    }
    /// <summary>原版拾取抛物线飞向背包按钮动画。</summary>
    private void PlayPickupFlightAnimation(ItemInstance item, GridPoint worldCell)
    {
        var tex = ItemDisplayHelper.ResolveItemIcon(_app, item);
        if (tex == null) return;

        Vector2 startScreen = _renderer.GridToScreenPosition(worldCell);
        bool isKey = item.Def.Id is BaseItemIds.IronKey or BaseItemIds.GoldenKey or BaseItemIds.CrystalKey or BaseItemIds.SkeletonKey;
        Vector2 endScreen = (isKey ? _logBtn : _bagBtn).GetGlobalRect().GetCenter();

        var flyer = new TextureRect
        {
            Texture = tex,
            Size = new Vector2(36f, 36f),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = 30
        };
        flyer.Position = startScreen - flyer.Size * 0.5f;
        _hudLayer.AddChild(flyer);

        var mid = (startScreen + endScreen) * 0.5f + new Vector2(0f, -64f);
        var tween = CreateTween();
        tween.TweenProperty(flyer, "position", mid - flyer.Size * 0.5f, 0.16)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(flyer, "scale", new Vector2(1.25f, 1.25f), 0.16);
        tween.TweenProperty(flyer, "position", endScreen - flyer.Size * 0.5f, 0.18)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        tween.Parallel().TweenProperty(flyer, "scale", new Vector2(0.45f, 0.45f), 0.18);
        tween.Parallel().TweenProperty(flyer, "modulate:a", 0.25f, 0.18);
        tween.TweenCallback(Callable.From(() => flyer.QueueFree()));
    }

    private void ExecuteSimpleCommand(IGameCommand cmd) => SubmitHeroAction(cmd);

    /// <summary>
    /// 统一提交英雄指令并对齐动画时序：有英雄动作或飞行弹道时先刷新镜头与 HUD，
    /// 等 <see cref="DungeonRenderer.HeroAnimationFinished"/> 触发后再推进怪物与环境回合。
    /// </summary>
    /// <param name="cmd">要执行的英雄指令。</param>
    /// <returns>是否成功消耗英雄时间执行。</returns>
    private bool SubmitHeroAction(IGameCommand cmd)
    {
        if (_session.State != SessionState.Playing || _renderer.IsVisualTimelineBusy || _session.HasPendingWorldTurns)
            return false;
        if (!_session.BeginHeroAction(cmd))
            return false;

        _camera.UpdateHeroPosition(DungeonRenderer.GridToWorldCenter(_session.Hero.Position));
        if (!_renderer.IsHeroAnimating && _session.HasPendingWorldTurns)
            CompletePendingWorldTurnsIfReady();
        else
            RefreshHud();
        return true;
    }

    private void CompletePendingWorldTurnsIfReady()
    {
        if (!_session.HasPendingWorldTurns || _renderer.IsHeroAnimating) return;
        _session.CompletePendingWorldTurns();
        _renderer.RefreshDynamicState();
        _camera.UpdateHeroPosition(DungeonRenderer.GridToWorldCenter(_session.Hero.Position));
        _input.NotifyWorldTurnCompleted();
        RefreshHud();
    }

    private void ToggleInventory()
    {
        if (_endOverlay.Visible) return;
        if (_inventoryDialog.Visible) _inventoryDialog.Close();
        else
        {
            CloseAllModalsExcept(_inventoryDialog);
            _inventoryDialog.Open(_session);
        }
        UpdateBlockingState();
    }

    private void SpawnScreenFloatingText(FloatingTextRequest req)
    {
        if (!IsInstanceValid(_floatingTextLayer)) return;
        Vector2 screenPos = _renderer.GetGlobalTransformWithCanvas() * req.WorldPos;
        float cameraZoom = IsInstanceValid(_camera) ? _camera.Zoom.X : _uiScale;
        _floatingTextLayer.Show(screenPos, req, _uiScale, cameraZoom);
    }

    private void OnExamineOrSearchPressed()
    {
        if (_endOverlay.Visible || _session.State != SessionState.Playing) return;

        if (_input.IsExamineMode)
        {
            RunDirectSearch();
            return;
        }

        CloseAllModalsExcept(null);
        _input.IsExamineMode = true;
        _examineSwitchBtn.Visible = false;
        _examineLabel.Text = _app.Text("ui.examine.prompt");
        _examineBanner.Visible = true;
    }

    private void ShortWait()
    {
        ExitExamineMode();
        _renderer.ShowHeroStatus("ui.wait.status");
        ExecuteSimpleCommand(new WaitCommand());
    }

    private void RunDirectSearch()
    {
        if (_endOverlay.Visible || _session.State != SessionState.Playing) return;
        ExitExamineMode();
        ExecuteSimpleCommand(new SearchCommand());
    }

    private void BeginTargeting(ItemInstance item, TargetingActionKind kind)
    {
        if (_endOverlay.Visible || _session.State != SessionState.Playing) return;
        CloseAllModalsExcept(null);
        _pendingTargetItem = item;
        _pendingTargetKind = kind;
        _input.IsExamineMode = false;
        _input.IsTargetMode = true;

        if (kind == TargetingActionKind.DeveloperPlacement && _session.ResolveDeveloperTool(item.Id) is { } tool)
        {
            ShowPlacementPrompt(tool);
            return;
        }
        string promptKey = kind switch
        {
            TargetingActionKind.DeveloperCell => "dev.target",
            TargetingActionKind.ShootGun => "ui.target.shoot",
            TargetingActionKind.ZapWand => "ui.target.zap",
            TargetingActionKind.ActivateArtifact => "ui.target.activate",
            _ => "ui.target.throw"
        };
        _examineSwitchBtn.Visible = false;
        _examineLabel.Text = _app.Text(promptKey);
        _examineBanner.Visible = true;
    }

    private void SwitchDeveloperPlacementTarget()
    {
        if (_pendingTargetItem is not { } item || _session.ResolveDeveloperTool(item.Id) is not { } tool
            || tool is not (DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor))
            return;
        CancelCellSelection();
        OpenDeveloperDialog(item, tool, place: true);
    }

    private void HandleTargetCell(GridPoint cell)
    {
        var item = _pendingTargetItem;
        var kind = _pendingTargetKind;
        if (kind == TargetingActionKind.DeveloperPlacement && item != null)
        {
            PlaceDeveloperSelection(item, cell);
            return;
        }
        if (kind == TargetingActionKind.DeveloperCell && item != null)
        {
            if (!_session.TeleportDeveloper(item.Id, cell))
            {
                _examineLabel.Text = _app.Text("dev.invalid_cell");
                return;
            }
            CancelCellSelection();
            FinishDeveloperAction(relocated: true);
            return;
        }
        CancelCellSelection();
        if (item == null || _session.State != SessionState.Playing) return;
        if (cell == _session.Hero.Position && kind != TargetingActionKind.ActivateArtifact)
        {
            AppendLog("$ui.target.invalid_self");
            return;
        }

        IGameCommand cmd = kind switch
        {
            TargetingActionKind.ShootGun => new ShootGunCommand(item.Id, cell),
            TargetingActionKind.ZapWand => new ZapWandCommand(item.Id, cell),
            TargetingActionKind.ActivateArtifact => new ActivateArtifactCommand(item.Id, cell),
            _ => new ThrowItemCommand(item.Id, cell)
        };
        ExecuteSimpleCommand(cmd);
    }

    private void CancelCellSelection()
    {
        _pendingTargetItem = null;
        if (IsInstanceValid(_input))
        {
            _input.IsExamineMode = false;
            _input.IsTargetMode = false;
        }
        if (IsInstanceValid(_examineSwitchBtn))
            _examineSwitchBtn.Visible = false;
        if (IsInstanceValid(_examineBanner))
            _examineBanner.Visible = false;
    }

    private void ExitExamineMode() => CancelCellSelection();

    private void HandleExamineCell(GridPoint cell)
    {
        ExitExamineMode();
        var map = _session.Map;
        if (!map.Contains(cell) || !map.Explored[map.Index(cell)])
        {
            _cellInfoDialog.OpenUnexplored();
            UpdateBlockingState();
            return;
        }

        if (cell == _session.Hero.Position)
        {
            OpenHeroInfo(0);
            return;
        }

        if (_session.Hero.FieldOfView.Contains(cell)
            && map.BlockingActorAt(cell) is Mob mob && mob.IsAlive)
        {
            _cellInfoDialog.OpenMob(mob);
            UpdateBlockingState();
            return;
        }

        var gi = map.GroundItems.FirstOrDefault(i => i.Position == cell);
        if (gi != null)
        {
            var inst = _session.GroundItem(gi.ItemInstanceId);
            _cellInfoDialog.OpenItem(inst, _session);
            UpdateBlockingState();
            return;
        }

        if (map.TryGetFacilityAt(cell, out var facility))
        {
            Action? close = null;
            if (map.BlockAt(cell) is {} block)
            {
                _renderer.HighlightGates(block.Gates.Select(g => g.Door).Where(p => map.Explored[map.Index(p)]));
                if (map[cell] == HelveticRolls.Core.World.TerrainType.OpenDoor && cell.ChebyshevDistance(_session.Hero.Position) == 1)
                    close = () => _input.CloseCellBlock(cell);
            }
            _cellInfoDialog.OpenFacility(facility, map, close);
            UpdateBlockingState();
            return;
        }

        var terrain = map.GroundAt(cell);
        _cellInfoDialog.OpenTerrain(terrain == HelveticRolls.Core.World.TerrainType.TrapHidden
            ? HelveticRolls.Core.World.TerrainType.Floor : terrain, map, cell);
        UpdateBlockingState();
    }

    private void HandleEscapePressed()
    {
        if (_selectionInfo != null) { _selectionInfo.Close(); return; }
        if (_developerDialog != null) { CloseDeveloperDialog(); return; }
        if (_rankingsDialog.Visible)
        {
            if (_rankingsDialog.TryHandleEscape()) UpdateBlockingState();
            return;
        }
        if (_endOverlay.Visible) return;

        if (_input.IsTargetMode || _input.IsExamineMode) { CancelCellSelection(); return; }
        if (_cellInfoDialog.Visible) { _cellInfoDialog.Close(); UpdateBlockingState(); return; }
        if (_settingsDialog.Visible) { _settingsDialog.Close(); UpdateBlockingState(); return; }
        if (_buffInfoDialog.Visible) { _buffInfoDialog.Close(); UpdateBlockingState(); return; }
        if (_inventoryDialog.Visible && _inventoryDialog.TryCloseSubModal()) return;
        if (_inventoryDialog.Visible) { _inventoryDialog.Close(); UpdateBlockingState(); return; }
        if (_alchemyPotDialog.Visible) { _alchemyPotDialog.Close(); UpdateBlockingState(); return; }
        if (_heroInfoDialog.Visible) { _heroInfoDialog.Close(); UpdateBlockingState(); return; }
        if (_journalDialog.Visible) { _journalDialog.Close(); UpdateBlockingState(); return; }

        TogglePauseMenu();
    }

    private void TogglePauseMenu()
    {
        if (_endOverlay.Visible) return;
        bool openNext = !_pauseOverlay.Visible;
        if (openNext)
        {
            CloseAllModalsExcept(_pauseOverlay);
            RebuildPauseMenuButtons();
        }
        _pauseOverlay.Visible = openNext;
        RefreshHud();
        UpdateBlockingState();
    }

    /// <summary>
    /// 按原版 WndGame.java 重建右上角系统菜单按钮：
    /// 存活时为「设置」+「主菜单」；死亡时中间插入「重新开始」。
    /// </summary>
    private void RebuildPauseMenuButtons()
    {
        if (!IsInstanceValid(_pauseButtonsBox)) return;
        foreach (Node child in _pauseButtonsBox.GetChildren()) child.QueueFree();

        int iconScale = _uiScale;
        int btnH = (int)MathF.Max(36f, 20f * _uiScale);

        var (settingsBtn, _) = PixelUiFactory.CreateStyledButton(
            _app.Text("ui.menu.settings"),
            PixelUiFactory.GetIcon(UiIcon.Prefs, iconScale),
            ChromeType.RedButton,
            _uiScale,
            () =>
            {
                _pauseOverlay.Visible = false;
                _settingsDialog.Open();
                UpdateBlockingState();
            },
            minHeight: btnH);
        _pauseButtonsBox.AddChild(settingsBtn);

        if (!_session.Hero.IsAlive)
        {
            var (restartBtn, _) = PixelUiFactory.CreateStyledButton(
                _app.Text("ui.pause.restart"),
                PixelUiFactory.GetIcon(UiIcon.Enter, iconScale),
                ChromeType.RedButton,
                _uiScale,
                RestartNewRun,
                textColor: new Color(1f, 0.88f, 0.35f),
                minHeight: btnH);
            _pauseButtonsBox.AddChild(restartBtn);
        }

        var (menuBtn, _) = PixelUiFactory.CreateStyledButton(
            _app.Text("ui.pause.main_menu"),
            PixelUiFactory.GetIcon(UiIcon.DisplayLand, iconScale),
            ChromeType.RedButton,
            _uiScale,
            ReturnToMainMenu,
            minHeight: btnH);
        _pauseButtonsBox.AddChild(menuBtn);
    }

    private void RestartNewRun()
    {
        _app.DisposeCurrentSession();
        GetTree().ChangeSceneToFile("res://scenes/HeroSelectScene.tscn");
    }

    /// <summary>确认前暂停连续输入，选择后才将跳坑、消耗钥匙或踩踏可见陷阱提交给回合调度器。</summary>
    private void ConfirmStep(string key, string? nameKey, Action execute)
    {
        if (_stepDialog != null) return;
        void Close()
        {
            _stepDialog = null;
            UpdateBlockingState();
        }
        string body = nameKey != null
            ? _app.Text(key, new Dictionary<string, object?> { ["name"] = _app.Text(nameKey) })
            : _app.Text(key);
        _stepDialog = PixelUiFactory.CreateOptionsModal(_modalLayer, _app.Text("ui.confirm"), body,
            [(_app.Text("ui.confirm"), () => { Close(); execute(); }), (_app.Text("ui.cancel"), Close)],
            onCancelled: Close);
        UpdateBlockingState();
    }

    private void UpdateBlockingState()
    {
        _input.IsUiBlocking = _stepDialog != null ||
            _developerDialog != null ||
            _inventoryDialog.Visible ||
            _alchemyPotDialog.Visible ||
            _heroInfoDialog.Visible ||
            _buffInfoDialog.Visible ||
            _journalDialog.Visible ||
            _rankingsDialog.Visible ||
            _settingsDialog.Visible ||
            _cellInfoDialog.Visible ||
            _pauseOverlay.Visible ||
            _endOverlay.Visible;
    }

    private void ShowEndStateIfFinished()
    {
        string scoreLine = _app.LastSubmittedRanking is { } rec
            ? "\n" + _app.Text("ui.end.score_line", new Dictionary<string, object?> { ["score"] = rec.Score.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) })
            : "";

        if (_session.State == SessionState.Victory)
        {
            _endBanner.Texture = PixelUiFactory.GetBanner(BannerType.BossSlain, 3);
            _endTitle.Text = _app.Text("ui.end.victory_title");
            _endDesc.Text = _app.Text("ui.end.victory_desc") + scoreLine;
            ShowEndOverlayWithFade();
        }
        else if (_session.State == SessionState.GameOver)
        {
            _endBanner.Texture = PixelUiFactory.GetBanner(BannerType.GameOver, 3);
            _endTitle.Text = _app.Text("ui.end.gameover_title");
            _endDesc.Text = _app.Text("ui.end.gameover_desc", new Dictionary<string, object?> { ["depth"] = _session.Map.Depth }) + scoreLine;
            ShowEndOverlayWithFade();
        }
    }

    private void ShowEndOverlayWithFade()
    {
        CloseAllModalsExcept(null);
        _endOverlay.Modulate = new Color(1f, 1f, 1f, 0f);
        _endOverlay.Visible = true;
        UpdateBlockingState();
        var tween = CreateTween();
        tween.TweenProperty(_endOverlay, "modulate:a", 1f, 0.4);
    }

    private void ReturnToMainMenu()
    {
        if (_session.State == SessionState.Playing && _session.Hero.IsAlive)
        {
            try { _app.SaveCurrentSlot(); }
            catch (Exception ex) { GD.PushError($"[Save] Failed to save before returning to main menu: {ex}"); }
        }
        _app.DisposeCurrentSession();
        GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
    }
}

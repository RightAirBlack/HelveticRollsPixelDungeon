using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRollsPixelDungeon.Audio;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering.Effects;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>
/// 像素地牢渲染层级：
/// 1. GroundLayer (Z=0)：地板、深渊拼合、流动水波与16向水岸边缘、墙体南立面 raised_wall、侧向门地板、陷阱；
/// 2. ItemLayer (Z=1) 统一承载地面物品；YSortLayer (Z=2) 负责英雄与怪物的前后遮挡；
/// 3. UpperWallLayer (Z=4)：墙顶 wall_internal（仅当南邻也是墙时）、墙北侧遮檐 wall_overhang（位于墙北格顶部，可遮挡墙后角色）、侧向门框与出口下沿；
/// 4. FxLayer (Z=10)：悬停光标、Boss 蓄力警告、像素粒子与飘血数字。
/// </summary>
public partial class DungeonRenderer : Node2D
{
    public const int TileSizePx = 16;
    private const float MoveTweenDuration = 0.10f;
    // 原版 CharSprite.perspectiveRaise = 6 / 16f：脚底相对地块下边界上抬 6 像素，视觉居中且避免被南墙遮檐遮挡。
    private const float DefaultPerspectiveRaise = 6f / 16f;

    private readonly GameApp _app = GameApp.Instance;
    private GameSession? _session;
    private SpriteSheetDef? _terrainSheet;
    private Texture2D? _waterTexture;
    private Texture2D? _shadowTexture;
    private readonly ShaderMaterial[] _waterMaterials = new ShaderMaterial[8];
    private int _loadedDepth = -1;

    private Node2D _groundLayer = null!;
    private Node2D _itemLayer = null!;
    private Node2D _ySortLayer = null!;
    private Node2D _upperWallLayer = null!;
    private Sprite2D _fogSprite = null!;
    private Image? _fogImage;
    private ImageTexture? _fogTexture;
    private Node2D _fxLayer = null!;
    private PixelParticleSystem _particles = null!;

    public event Action<FloatingTextRequest>? FloatingTextRequested;

    // 静态节点按绘制坐标归组，局部刷新时连同本格的门框、遮檐一起替换。
    private readonly Dictionary<GridPoint, List<CanvasItem>> _cellVisuals = [];
    private TerrainType[] _drawnTerrain = [];
    private readonly HashSet<GridPoint> _dirtyTiles = [];

    private readonly Dictionary<string, FacilityVisual> _facilityNodes = [];
    private readonly Dictionary<GridPoint, Sprite2D> _trapNodes = [];
    private readonly List<FacilityVisual> _disguises = [];
    private Sprite2D? _exitSprite;
    private readonly Dictionary<string, ItemSprite2D> _itemNodes = [];
    private readonly Dictionary<string, ActorVisual> _actorNodes = [];
    private readonly Dictionary<GridPoint, ColorRect> _chargeOverlays = [];
    private readonly List<IDisposable> _subscriptions = [];

    private readonly List<Line2D> _gateMarks = [];
    private readonly HashSet<GridPoint> _wallTorches = [];
    private float _prisonTimer;

    /// <summary>只描出检视时已探索的同组门，不借联动关系揭开未知地形。</summary>
    public void HighlightGates(IEnumerable<GridPoint> gates)
    {
        foreach (var mark in _gateMarks) mark.QueueFree();
        _gateMarks.Clear();
        foreach (var pos in gates)
        {
            var line = new Line2D
            {
                Position = GridToWorldCenter(pos), Width = 1f, DefaultColor = new Color("ffcf60"),
                Points = [new(-7,-7), new(7,-7), new(7,7), new(-7,7), new(-7,-7)]
            };
            _fxLayer.AddChild(line);
            _gateMarks.Add(line);
        }
    }

    private float _pulseTime;
    private float _chargeParticleTimer;
    private bool _isHeroSleeping;
    private int _lastHeroStrength = -1;

    private readonly VisualSequenceQueue _sequenceQueue = new();
    private readonly VanillaFxFactory _vanillaFx = new();
    private readonly BlobRenderer _blobRenderer = new();
    private bool _deferSyncUntilImpact;
    private GridPoint? _openingChest;

    public bool IsOpeningChest => _openingChest.HasValue;

    public bool IsVisualTimelineBusy => _sequenceQueue.IsBusy;
    public bool IsHeroAnimating => _sequenceQueue.IsHeroAnimating;
    public event Action? HeroAnimationFinished;

    private sealed class FacilityVisual
    {
        public required Node2D LowerRoot { get; init; }
        public required Sprite2D LowerSprite { get; init; }
        public required Node2D UpperRoot { get; init; }
        public required Sprite2D UpperSprite { get; init; }
        public required FacilityInstance Instance { get; init; }
        public int ChestHeight { get; set; }
    }

    private sealed class ActorVisual
    {
        public required Node2D Root { get; init; }
        public required Sprite2D Sprite { get; init; }
        public required Character Actor { get; init; }
        public required SpriteSheetDef Sheet { get; init; }
        public string Anim { get; set; } = SpriteKeys.Idle;
        public float AnimTimer { get; set; }
        public GridPoint LogicalCell { get; set; }
        public Tween? MoveTween { get; set; }
        public Tween? AttackTween { get; set; }
        public Vector2 BaseSpriteOffset { get; set; }
        public ColorRect? HealthBarBg { get; init; }
        public ColorRect? HealthBarFill { get; init; }
        public float HealthBarWidth { get; init; }
        public Sprite2D? EmotionIcon { get; set; }
        public UiIcon? Emotion { get; set; }
        public float EmotionPhase { get; set; }
        public bool IsDying { get; set; }
        public Sprite2D? Halo { get; set; }
    }

    public override void _Ready()
    {
        TextureFilter = TextureFilterEnum.Nearest;

        _groundLayer = new Node2D { Name = "GroundLayer", ZIndex = 0 };
        _itemLayer = new Node2D { Name = "ItemLayer", YSortEnabled = true, ZIndex = 1 };
        _ySortLayer = new Node2D { Name = "YSortLayer", YSortEnabled = true, ZIndex = 2 };
        _upperWallLayer = new Node2D { Name = "UpperWallLayer", ZIndex = 4 };
        _fogSprite = new Sprite2D
        {
            Name = "FogOfWarLayer",
            ZIndex = 8,
            Centered = false,
            TextureFilter = TextureFilterEnum.Linear,
            Scale = new Vector2(TileSizePx * 0.5f, TileSizePx * 0.5f)
        };
        _fxLayer = new Node2D { Name = "FxLayer", ZIndex = 10 };
        _particles = new PixelParticleSystem { Name = "PixelParticles" };

        AddChild(_groundLayer);
        AddChild(_itemLayer);
        AddChild(_ySortLayer);
        AddChild(_upperWallLayer);
        _blobRenderer.AttachTo(this);
        AddChild(_fogSprite);
        AddChild(_fxLayer);
        _fxLayer.AddChild(_particles);

        _shadowTexture = _app.Textures.LoadTexture("res://assets/interfaces/shadow.png");

        var waterShader = new Shader
        {
            Code = """
                   shader_type canvas_item;
                   uniform vec2 tile_offset = vec2(0.0, 0.0);
                   uniform bool deep = false;
                   void fragment() {
                       // 对 32x32 完整水纹纹理采样四分之一格并做平滑平铺卷动，绝不触及 Region 边界造成白条闪烁。
                       vec2 uv = fract(UV * 0.5 + tile_offset - vec2(0.0, TIME * 5.0 * TEXTURE_PIXEL_SIZE.y));
                       COLOR = texture(TEXTURE, uv);
                       if (deep) COLOR.rgb *= vec3(0.45, 0.64, 0.87);
                   }
                   """
        };
        // 按深浅与 2×2 水纹相位共享材质，流水层不再为每一格复制着色器参数。
        for (int i = 0; i < _waterMaterials.Length; i++)
        {
            var material = new ShaderMaterial { Shader = waterShader };
            material.SetShaderParameter("deep", i >= 4);
            material.SetShaderParameter("tile_offset", new Vector2((i & 1) * 0.5f, ((i >> 1) & 1) * 0.5f));
            _waterMaterials[i] = material;
        }
    }

    public static Vector2 GridToWorldCenter(GridPoint cell) =>
        new((cell.X + 0.5f) * TileSizePx, (cell.Y + 0.5f) * TileSizePx);

    public GridPoint WorldToGrid(Vector2 worldPos) =>
        new(Mathf.FloorToInt(worldPos.X / TileSizePx), Mathf.FloorToInt(worldPos.Y / TileSizePx));

    /// <summary>将地牢格中心转换为屏幕坐标（用于拾取物品飞入背包等 HUD 动效）。</summary>
    public Vector2 GridToScreenPosition(GridPoint cell)
    {
        Vector2 world = GridToWorldCenter(cell);
        return GetViewport() != null ? GetViewport().GetCanvasTransform() * world : world;
    }

    /// <summary>保留兼容接口；按原版桌面习惯不再渲染鼠标悬停高亮块。</summary>
    public void SetHoverCell(GridPoint? cell) { }

    public void BindSession(GameSession session)
    {
        UnbindSession();
        _session = session;
        _loadedDepth = -1;
        _lastHeroStrength = (int)session.Hero.Stats.GetFinal(BaseStatIds.Strength);

        _subscriptions.Add(session.GameplayEvents.Subscribe<FloorChangedEvent>(_ => RebuildFloor(), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<TurnAdvancedEvent>(_ => OnTurnAdvanced(), priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<MoveEvent>(OnEntityMoved, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<SearchPerformedEvent>(OnSearchPerformed, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<TrapTriggeredEvent>(OnTrapTriggered, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<SecretsRevealedEvent>(e =>
        {
            _sequenceQueue.ScheduleImpact(_sequenceQueue.CurrentFlightDelay, () =>
            {
                foreach (var cell in e.Cells) _particles.EmitDiscover(GridToWorldCenter(cell));
            });
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<CombatEvent>(OnCombat, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<HealthChangedEvent>(OnHealthChanged, priority: EventPriority.Presentation));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ProjectileFiredEvent>(OnProjectileFired));
        _subscriptions.Add(session.GameplayEvents.Subscribe<EnchantmentTriggeredEvent>(OnEnchantmentTriggered, priority: EventPriority.Presentation));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ItemVisualActionEvent>(OnItemVisualAction));
        _subscriptions.Add(session.PresentationEvents.Subscribe<BeamVisualEvent>(OnBeamVisual));
        _subscriptions.Add(session.PresentationEvents.Subscribe<LightningArcsEvent>(OnLightningArcs));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ConeVisualEvent>(OnConeVisual));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ExplosionVisualEvent>(OnExplosionVisual));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ChainsVisualEvent>(OnChainsVisual));
        _subscriptions.Add(session.PresentationEvents.Subscribe<SplashVisualEvent>(OnSplashVisual));
        _subscriptions.Add(session.PresentationEvents.Subscribe<ScreenFlashEvent>(OnScreenFlash));
        _subscriptions.Add(session.PresentationEvents.Subscribe<SpellSpriteEvent>(OnSpellSprite));
        _subscriptions.Add(session.PresentationEvents.Subscribe<FlareVisualEvent>(OnFlareVisual));
        _subscriptions.Add(session.GameplayEvents.Subscribe<LevelUpEvent>(e =>
        {
            SpawnFloatingText(
                e.HeroId,
                _app.Text("ui.combat.level_up", new Dictionary<string, object?> { ["level"] = e.Level }),
                new Color(1f, 0.88f, 0.3f),
                FloatingTextIcon.Experience,
                shouldScale: true);
            if (_actorNodes.TryGetValue(e.HeroId, out var vis))
                _particles.EmitSpeck(vis.Root.Position + new Vector2(0f, -8f), SpeckType.Star, 12);
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<BossChargeEvent>(UpdateChargeWarning, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<MimicRevealedEvent>(e =>
        {
            // 突袭伤害会紧跟揭露事件，须先创建怪物节点才能播放首次攻击。
            if (session.Hero.Position.ChebyshevDistance(e.Position) == 1) RefreshDynamicState();
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<CellBlockChangedEvent>(e =>
        {
            if (_actorNodes.TryGetValue(session.Hero.Id, out var vis) && e.Position.X != session.Hero.Position.X)
                vis.Sprite.FlipH = e.Position.X < session.Hero.Position.X;
            PlayHeroAnim(SpriteKeys.Operate);
            _sequenceQueue.BeginHeroAnimation(GetAnimDuration(session.Hero.Id, SpriteKeys.Operate));
        }, priority: EventPriority.Presentation));
        _subscriptions.Add(session.GameplayEvents.Subscribe<LockOpenedEvent>(e =>
        {
            if (e.IsChest)
            {
                BeginChestOpening(e.Position);
                return;
            }
            if (e.Position == session.Map.ExitPos && _exitSprite != null)
                _exitSprite.Texture = _app.Textures.GetNamedFrame(_terrainSheet!, SpriteKeys.UnlockedExit);
            PlayHeroAnim(SpriteKeys.Operate);
            _sequenceQueue.BeginHeroAnimation(0.22f);
        }, priority: EventPriority.Presentation));

        RebuildFloor();
    }

    public void UnbindSession()
    {
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _session = null;
        _lastHeroStrength = -1;
        ClearLayers();
    }

    public override void _ExitTree() => UnbindSession();

    public override void _Process(double delta)
    {
        // 致命坠落不会发出可自动存档的换层事件，旧层的火把和粒子坐标不能沿用到新地图。
        if (_session != null && _loadedDepth != _session.Map.Depth) RebuildFloor();
        float dt = (float)delta;
        _pulseTime += dt;
        bool wasHeroAnimating = _sequenceQueue.IsHeroAnimating;
        _sequenceQueue.Tick(delta);
        if (wasHeroAnimating && !_sequenceQueue.IsHeroAnimating)
        {
            if (_openingChest is { } chest) FinishChestOpening(chest);
            HeroAnimationFinished?.Invoke();
            if (_session != null && _actorNodes.TryGetValue(_session.Hero.Id, out var heroRunVis)
                && heroRunVis.Anim == SpriteKeys.Run
                && (heroRunVis.MoveTween is not { } heroMove || !heroMove.IsRunning()))
            {
                SetActorAnim(_session.Hero.Id, SpriteKeys.Idle);
            }
        }
        _prisonTimer -= dt;
        if (_prisonTimer <= 0 && _session != null)
        {
            _prisonTimer = 0.16f;
            foreach (var pos in _wallTorches)
                if (_session.Map.Visible[_session.Map.Index(pos)])
                    _particles.EmitParticle(GridToWorldCenter(pos), ParticleKind.Flame, 1);
            foreach (var mob in _session.Mobs)
                if (mob.SummonAt is {} spot && _session.Hero.FieldOfView.Contains(spot))
                    _particles.EmitParticle(GridToWorldCenter(spot), ParticleKind.Shadow, 3);
        }
        _blobRenderer.Tick(delta, _session, _particles, GridToWorldCenter);
        foreach (var node in _disguises)
        {
            var mob = _app.Data.Database.Mobs[node.Instance.MimicId!];
            if (mob.SpriteSheetId == null || !_app.Data.Database.Sprites.TryGet(mob.SpriteSheetId, out var sheet)
                || !sheet.Animations.TryGetValue(SpriteKeys.Hiding, out var anim) || anim.Frames.Count == 0) continue;
            int frame = (int)(_pulseTime * anim.Fps) % anim.Frames.Count;
            node.LowerSprite.Texture = _app.Textures.GetFrame(sheet, anim.Frames[frame]);
            // 伪装帧比真箱高两像素，仍按同一箱底对齐。
            node.LowerSprite.Offset = new Vector2(0f, node.ChestHeight - sheet.FrameHeight);
        }

        // 驱动所有角色帧动画与平滑移动/死亡过渡（支持 attack/zap/operate/read/pumpAttack 单次后回 idle）。
        foreach (var (id, vis) in _actorNodes)
        {
            if (vis.Emotion != null && !vis.IsDying && vis.Root.Visible) PulseEmotion(vis, dt);
            if (!vis.Sheet.Animations.TryGetValue(vis.Anim, out var anim) || anim.Frames.Count == 0)
                continue;

            vis.AnimTimer += dt * MathF.Max(1f, (float)anim.Fps);
            int idx = (int)vis.AnimTimer;

            bool isOneShot = vis.Anim is SpriteKeys.Attack or SpriteKeys.Zap or SpriteKeys.Operate or SpriteKeys.Read or SpriteKeys.PumpAttack;
            if (isOneShot && idx >= anim.Frames.Count)
            {
                SetActorAnim(id, vis.MoveTween is { } mt && mt.IsRunning() ? SpriteKeys.Run : SpriteKeys.Idle);
                continue;
            }

            // 死亡动画停在末帧，淡出期间仍使用同一套外观。
            int step = vis.Anim == SpriteKeys.Die ? Math.Min(idx, anim.Frames.Count - 1) : idx % anim.Frames.Count;
            int frame = anim.Frames[step];
            var tex = vis.Actor is Mob
                ? _app.MobSprites.Frame(vis.Sheet, frame)
                : _app.Textures.GetFrame(vis.Sheet, frame + ResolveHeroArmorFrameOffset(vis));
            if (tex != null) vis.Sprite.Texture = tex;
        }

        // Boss 蓄力红色脉冲圈与粘咕邪能毒火粒子。
        if (_chargeOverlays.Count > 0)
        {
            float alpha = 0.22f + 0.16f * Mathf.Sin(_pulseTime * 8f);
            foreach (var rect in _chargeOverlays.Values)
                rect.Color = new Color(1f, 0.15f, 0.15f, alpha);

            _chargeParticleTimer -= dt;
            if (_chargeParticleTimer <= 0f)
            {
                _chargeParticleTimer = 0.16f;
                if (_session != null)
                {
                    foreach (var m in _session.Mobs.Where(m => m.IsAlive && m.IsCharging))
                    {
                        if (_actorNodes.TryGetValue(m.Id, out var bossVis) && bossVis.Root.Visible)
                        {
                            _particles.EmitParticle(bossVis.Root.Position + new Vector2(0f, -6f), ParticleKind.Elmo, 2);
                            _particles.EmitParticle(bossVis.Root.Position + new Vector2(0f, -6f), ParticleKind.Shadow, 1);
                        }
                    }
                }
            }
        }
    }

    public void RebuildFloor()
    {
        if (_session == null) return;
        _terrainSheet = _app.Data.Database.TerrainSheet(_session.Region);
        _waterTexture = _terrainSheet.WaterTexture is { } waterPath ? _app.Textures.LoadTexture(waterPath) : null;

        ClearLayers();
        var map = _session.Map;
        _loadedDepth = map.Depth;
        _drawnTerrain = map.Terrain.ToArray();

        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
                BuildTerrainCell(map, new GridPoint(x, y));
        }

        // 初始化原版 2x2 像素/格的战争迷雾缓冲
        _fogImage = Image.CreateEmpty(Math.Max(1, map.Width * 2), Math.Max(1, map.Height * 2), false, Image.Format.Rgba8);
        _fogImage.Fill(Colors.Black);
        _fogTexture = ImageTexture.CreateFromImage(_fogImage);
        _fogSprite.Texture = _fogTexture;
        _fogSprite.Position = Vector2.Zero;

        RefreshDynamicState();
    }

    public void RefreshDynamicState()
    {
        if (_session == null) return;
        var map = _session.Map;
        if (_loadedDepth != map.Depth)
        {
            _deferSyncUntilImpact = false;
            RebuildFloor();
            return;
        }
        if (_deferSyncUntilImpact || IsOpeningChest) return;

        // 1. 地形与静态贴图保持原色可见，完全由 2×2 线性过滤的战争迷雾层完成柔边过渡、压暗与墙外遮黑。
        SyncTerrain(map);
        UpdateFogOfWar(map);

        // 2. 同步静态设施（含横向侧门纯门板开关显隐与门框分离、高草踩平状态切换）。
        SyncFacilities(map);

        // 3. 同步地面物品。
        SyncGroundItems(map);

        // 4. 同步英雄与怪物。
        SyncActors(map);

        // 5. 若场上不再有蓄力中的 Boss，清理红色警示格。
        if (!_session.Mobs.Any(m => m.IsCharging && m.IsAlive))
            ClearChargeOverlays();

        int currentStr = (int)_session.Hero.Stats.GetFinal(BaseStatIds.Strength);
        if (_lastHeroStrength > 0 && currentStr > _lastHeroStrength)
        {
            int diff = currentStr - _lastHeroStrength;
            SpawnFloatingText(
                _session.Hero.Id,
                diff.ToString(),
                new Color(0.45f, 1f, 0.55f),
                FloatingTextIcon.Strength,
                shouldScale: true);
        }
        _lastHeroStrength = currentStr;
        _sequenceQueue.EndTurnCapture();
    }

    /// <summary>
    /// 严格复刻原版 FogOfWar.java：
    /// 每格占 2×2 像素并以 Linear 双线性过滤放大 8 倍覆盖在地形与上层墙之上，
    /// 对内部墙区分左右半格并检查邻格与下邻格可见性，实现探索边缘柔和过渡且墙外全黑不透光。
    /// </summary>
    public void UpdateFogOfWar(LevelMap map)
    {
        if (_fogImage == null || _fogTexture == null) return;
        if (_fogImage.GetWidth() != map.Width * 2 || _fogImage.GetHeight() != map.Height * 2) return;

        int brightnessIdx = Math.Clamp(_app.Settings.Brightness + 1, 0, 2);
        float visitedAlpha = brightnessIdx switch
        {
            0 => 0xCC / 255f,
            2 => 0x55 / 255f,
            _ => 0x99 / 255f
        };

        var cVisible = new Color(0f, 0f, 0f, 0f);
        var cVisited = new Color(0f, 0f, 0f, visitedAlpha);
        var cInvisible = Colors.Black;

        Color FogToColor(int state) => state switch
        {
            0 => cVisible,
            1 => cVisited,
            _ => cInvisible
        };

        int GetCellFog(int x, int y)
        {
            if (x < 0 || y < 0 || x >= map.Width || y >= map.Height) return 3;
            var p = new GridPoint(x, y);
            if (_session!.Hero.FieldOfView.Contains(p)) return 0;
            if (map.Explored[map.Index(p)]) return 1;
            return 3;
        }

        void FillCell(int x, int y, Color col) =>
            _fogImage.FillRect(new Rect2I(x * 2, y * 2, 2, 2), col);

        void FillLeft(int x, int y, Color col) =>
            _fogImage.FillRect(new Rect2I(x * 2, y * 2, 1, 2), col);

        void FillRight(int x, int y, Color col) =>
            _fogImage.FillRect(new Rect2I(x * 2 + 1, y * 2, 1, 2), col);

        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                int cellFog = GetCellFog(x, y);
                if (cellFog == 3)
                {
                    FillCell(x, y, cInvisible);
                    continue;
                }

                if (IsWall(map, x, y))
                {
                    if (y + 1 >= map.Height)
                    {
                        FillCell(x, y, cInvisible);
                    }
                    else if (IsWall(map, x, y + 1))
                    {
                        // 内部墙体分左右半格判定
                        if (x > 0)
                        {
                            if (IsWall(map, x - 1, y))
                            {
                                if (IsWall(map, x - 1, y + 1))
                                    FillLeft(x, y, cInvisible);
                                else
                                {
                                    int f = Math.Max(cellFog, Math.Max(GetCellFog(x - 1, y + 1), GetCellFog(x - 1, y)));
                                    FillLeft(x, y, FogToColor(f));
                                }
                            }
                            else
                            {
                                int f = Math.Max(cellFog, GetCellFog(x - 1, y));
                                FillLeft(x, y, FogToColor(f));
                            }
                        }
                        else
                        {
                            FillLeft(x, y, cInvisible);
                        }

                        if (x + 1 < map.Width)
                        {
                            if (IsWall(map, x + 1, y))
                            {
                                if (IsWall(map, x + 1, y + 1))
                                    FillRight(x, y, cInvisible);
                                else
                                {
                                    int f = Math.Max(cellFog, Math.Max(GetCellFog(x + 1, y + 1), GetCellFog(x + 1, y)));
                                    FillRight(x, y, FogToColor(f));
                                }
                            }
                            else
                            {
                                int f = Math.Max(cellFog, GetCellFog(x + 1, y));
                                FillRight(x, y, FogToColor(f));
                            }
                        }
                        else
                        {
                            FillRight(x, y, cInvisible);
                        }
                    }
                    else
                    {
                        // 面向相机的南立面墙体：取自身与正南格更暗的一档
                        int f = Math.Max(cellFog, GetCellFog(x, y + 1));
                        FillCell(x, y, FogToColor(f));
                    }
                }
                else
                {
                    FillCell(x, y, FogToColor(cellFog));
                }
            }
        }

        _fogTexture.Update(_fogImage);
    }

    /// <summary>暗门、积水和烧毁地形会改变周围八格的拼接。只重绘受影响的静态格，保留同层的动作与粒子。</summary>
    private void SyncTerrain(LevelMap map)
    {
        _dirtyTiles.Clear();
        for (int i = 0; i < _drawnTerrain.Length; i++)
        {
            var old = _drawnTerrain[i];
            var tile = map.Terrain[i];
            if (old == tile) continue;
            _drawnTerrain[i] = tile;
            if (old.IsDoor() && tile.IsDoor() || old.IsTrap() && (tile.IsTrap() || tile == TerrainType.Floor)
                || old == TerrainType.HighGrass && tile == TerrainType.Grass) continue;
            var cell = new GridPoint(i % map.Width, i / map.Width);
            _dirtyTiles.Add(cell);
            foreach (var neighbor in cell.Neighbors8())
                if (map.Contains(neighbor)) _dirtyTiles.Add(neighbor);
        }
        foreach (var cell in _dirtyTiles)
        {
            var bucket = GetCellBucket(cell);
            foreach (var node in bucket)
            {
                node.Hide();
                node.QueueFree();
            }
            bucket.Clear();
            _trapNodes.Remove(cell);
            _wallTorches.Remove(cell);
            BuildTerrainCell(map, cell);
        }
    }

    private void BuildTerrainCell(LevelMap map, GridPoint p)
    {
        if (_terrainSheet == null) return;
        var terrain = map.GroundAt(p);
        var bucket = GetCellBucket(p);
        var worldOrigin = new Vector2(p.X * TileSizePx, p.Y * TileSizePx);

        if (terrain == TerrainType.Wall)
        {
            bool southIsWall = IsWall(map, p.X, p.Y + 1);
            if (!southIsWall)
            {
                // 南邻不是墙：在地面层绘制墙体南立面（绝不在上层画 wall_internal 盖住南立面！）。
                int faceMask = (!IsWall(map, p.X + 1, p.Y) ? 1 : 0) + (!IsWall(map, p.X - 1, p.Y) ? 2 : 0);
                var southDoor = GetDoorAt(map, p.X, p.Y + 1);
                string faceFrame;
                if (southDoor != null)
                {
                    faceFrame = $"{SpriteKeys.RaisedWallDoorPrefix}{faceMask}";
                }
                else
                {
                    int hash = ((p.X * 37) ^ (p.Y * 17)) & 7;
                    string prefix = hash == 0 ? SpriteKeys.RaisedWallDeco
                        : hash == 3 ? SpriteKeys.RaisedWallAlt
                        : SpriteKeys.RaisedWall;
                    if (hash == 0 && map.RegionId == BaseRegionIds.Prison)
                        _wallTorches.Add(p);
                    faceFrame = $"{prefix}_{faceMask}";
                }

                AddStaticTile(_groundLayer, _terrainSheet, faceFrame, worldOrigin, bucket);
            }
            else
            {
                // 南邻也是墙（或地图边界）：在 UpperWallLayer（角色层之上）绘制 16 向实心墙顶。
                int internalMask =
                    (!IsWall(map, p.X + 1, p.Y) ? 1 : 0) +
                    (!IsWall(map, p.X + 1, p.Y + 1) ? 2 : 0) +
                    (!IsWall(map, p.X - 1, p.Y + 1) ? 4 : 0) +
                    (!IsWall(map, p.X - 1, p.Y) ? 8 : 0);
                AddStaticTile(_upperWallLayer, _terrainSheet, $"{SpriteKeys.WallInternalPrefix}{internalMask}", worldOrigin, bucket);
            }
            return;
        }

        // --- 非墙格子：GroundLayer ---
        if (terrain.IsWater())
        {
            if (_waterTexture != null)
            {
                int phase = (p.X & 1) + 2 * (p.Y & 1) + (terrain == TerrainType.DeepWater ? 4 : 0);
                float scaleX = TileSizePx / MathF.Max(1f, _waterTexture.GetWidth());
                float scaleY = TileSizePx / MathF.Max(1f, _waterTexture.GetHeight());
                var waterRect = new Sprite2D
                {
                    Texture = _waterTexture,
                    Material = _waterMaterials[phase],
                    Centered = false,
                    Position = worldOrigin,
                    Scale = new Vector2(scaleX, scaleY),
                    TextureFilter = TextureFilterEnum.Nearest
                };
                _groundLayer.AddChild(waterRect);
                bucket.Add(waterRect);
            }
            // 水道从木桥下穿过，桥侧不拼接石质岸线。
            bool IsBank(GridPoint q)
            {
                if (!map.Contains(q)) return false;
                var tile = map.GroundAt(q);
                return tile is TerrainType.Floor or TerrainType.Grass or TerrainType.HighGrass
                    or TerrainType.Entrance or TerrainType.Exit or TerrainType.Barricade or TerrainType.Statue
                    or TerrainType.TrapVisible or TerrainType.TrapHidden or TerrainType.OpenDoor or TerrainType.ClosedDoor;
            }
            int waterMask =
                (IsBank(new(p.X, p.Y - 1)) ? 1 : 0) +
                (IsBank(new(p.X + 1, p.Y)) ? 2 : 0) +
                (IsBank(new(p.X, p.Y + 1)) ? 4 : 0) +
                (IsBank(new(p.X - 1, p.Y)) ? 8 : 0);
            AddStaticTile(_groundLayer, _terrainSheet, $"{SpriteKeys.WaterMaskPrefix}{waterMask}", worldOrigin, bucket);
        }
        else if (terrain == TerrainType.Chasm)
        {
            string chasmFrame = SpriteKeys.Chasm;
            if (p.Y > 0)
            {
                var north = new GridPoint(p.X, p.Y - 1);
                var northTerrain = map.GroundAt(north);
                if (northTerrain == TerrainType.Wall || map[north].IsDoor()) chasmFrame = SpriteKeys.ChasmWall;
                else if (northTerrain is TerrainType.WoodenBridge or TerrainType.CellFloor) chasmFrame = SpriteKeys.ChasmFloorSp;
                else if (northTerrain.IsWater()) chasmFrame = SpriteKeys.ChasmWater;
                else if (northTerrain != TerrainType.Chasm) chasmFrame = SpriteKeys.ChasmFloor;
            }
            AddStaticTile(_groundLayer, _terrainSheet, chasmFrame, worldOrigin, bucket);
        }
        else if (IsSidewaysDoorCell(map, p))
        {
            AddStaticTile(_groundLayer, _terrainSheet, SpriteKeys.DoorSidewaysFloor, worldOrigin, bucket);
        }
        else
        {
            bool isBossExitFloor = _session != null && _session.IsSpecialExit;
            string groundFrame = terrain switch
            {
                TerrainType.Grass => ((p.X + p.Y) & 1) == 0 ? SpriteKeys.Grass : SpriteKeys.GrassAlt,
                TerrainType.Entrance => SpriteKeys.Entrance,
                TerrainType.Exit => map.IsExitLocked ? SpriteKeys.LockedExit
                    : isBossExitFloor ? SpriteKeys.UnlockedExit : SpriteKeys.Exit,
                TerrainType.Pedestal => SpriteKeys.Pedestal,
                TerrainType.WoodenBridge or TerrainType.CellFloor => ((p.X * 7 + p.Y * 13) & 3) == 0 ? SpriteKeys.FloorSpAlt : SpriteKeys.FloorSp,
                _ => ((p.X * 7 + p.Y * 13) & 3) == 0 ? SpriteKeys.FloorAlt1
                    : ((p.X * 11 + p.Y * 5) & 7) == 0 ? SpriteKeys.FloorDeco
                    : SpriteKeys.Floor
            };
            var floor = AddStaticTile(_groundLayer, _terrainSheet, groundFrame, worldOrigin, bucket);
            if (terrain == TerrainType.Exit) _exitSprite = floor;
        }

        // --- 关键修复：若南邻 (x, y+1) 在地图内且是墙，在本格的 UpperWallLayer 绘制墙顶北侧透视遮檐 wall_overhang；
        //     若本格自身是横向夹墙门，则改画 4 向侧门门框下半截 door_sideways_frame_{mask}（开门与关门全程常驻）。 ---
        bool hanging = map.RegionId == BaseRegionIds.Prison && terrain == TerrainType.Chasm &&
            p.Y > 0 && map[new(p.X,p.Y-1)] == TerrainType.Chasm && (p.X * 23 + p.Y * 17) % 5 == 0;
        if (terrain == TerrainType.Cage || hanging)
        {
            var cage = _app.Data.Database.Sprites[hanging ? BaseVisualIds.HangingCage : BaseVisualIds.PrisonCage];
            var sprite = AddStaticTile(_ySortLayer, cage, hanging ? SpriteKeys.Alternate : SpriteKeys.Intact, worldOrigin, bucket);
            if (sprite != null)
            {
                sprite.Position = worldOrigin + new Vector2(0, TileSizePx);
                sprite.Offset = new Vector2(0, -cage.FrameHeight);
            }
        }

        var southPos = new GridPoint(p.X, p.Y + 1);
        if (map.Contains(southPos) && map.GroundAt(southPos) == TerrainType.Wall)
        {
            int overhangMask =
                (!IsWall(map, p.X + 1, p.Y + 1) ? 1 : 0) +
                (!IsWall(map, p.X - 1, p.Y + 1) ? 2 : 0);
            string overhangFrame = IsSidewaysDoorCell(map, p)
                ? $"{SpriteKeys.DoorSidewaysFramePrefix}{overhangMask}"
                : $"{SpriteKeys.WallOverhangPrefix}{overhangMask}";
            AddStaticTile(_upperWallLayer, _terrainSheet, overhangFrame, worldOrigin, bucket);
        }

        // 仅当 Boss 墙门出口位于本格以北时，在本格绘制 exit_underhang 下沿过渡，普通楼梯不再错叠。
        if (p.Y > 0 && _session != null)
        {
            var north = new GridPoint(p.X, p.Y - 1);
            if (map.GroundAt(north) == TerrainType.Exit && (map.IsExitLocked || _session.IsSpecialExit))
                AddStaticTile(_upperWallLayer, _terrainSheet, SpriteKeys.ExitUnderhang, worldOrigin, bucket);
        }

    }

    /// <summary>陷阱独立于静态地板刷新，搜索、法术揭示和触发后都按实际格与 TrapDef 重取图案。</summary>
    private void SyncTrap(LevelMap map, GridPoint p)
    {
        var trap = map.TrapAt(p);
        if (trap == null || !trap.IsVisible || !_app.Data.Database.Traps.TryGet(trap.TrapId, out var def))
        {
            if (_trapNodes.Remove(p, out var old))
            {
                GetCellBucket(p).Remove(old);
                old.QueueFree();
            }
            return;
        }
        string frame = trap.IsActive ? def.ActiveFrame : def.SpentFrame;
        var sheet = _app.Data.Database.Sprites[def.SpriteSheetId];
        if (_trapNodes.TryGetValue(p, out var sprite))
            sprite.Texture = _app.Textures.GetNamedFrame(sheet, frame);
        else if (AddStaticTile(_groundLayer, sheet, frame, new Vector2(p.X, p.Y) * TileSizePx, GetCellBucket(p)) is {} tile)
            _trapNodes.Add(p, tile);
    }

    private List<CanvasItem> GetCellBucket(GridPoint p)
    {
        if (!_cellVisuals.TryGetValue(p, out var bucket))
        {
            bucket = [];
            _cellVisuals[p] = bucket;
        }
        return bucket;
    }

    private Sprite2D? AddStaticTile(Node2D layer, SpriteSheetDef sheet, string frameName, Vector2 worldPos, List<CanvasItem> bucket)
    {
        var tex = _app.Textures.GetNamedFrame(sheet, frameName);
        if (tex == null) return null;
        var tf = SpriteTransformMath.Compute(sheet, sheet.FrameWidth, sheet.FrameHeight, TileSizePx);
        var sprite = new Sprite2D
        {
            Texture = tex,
            Centered = false,
            Position = worldPos + new Vector2((float)tf.OriginOffsetPxX, (float)tf.OriginOffsetPxY),
            Scale = new Vector2((float)tf.ScaleX, (float)tf.ScaleY),
            TextureFilter = TextureFilterEnum.Nearest
        };
        layer.AddChild(sprite);
        bucket.Add(sprite);
        return sprite;
    }

    private void SyncFacilities(LevelMap map)
    {
        _disguises.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                var p = new GridPoint(x, y);
                SyncTrap(map, p);
                if (!map.TryGetFacilityAt(p, out var f)) continue;
                seen.Add(f.Id);

                if (!_facilityNodes.TryGetValue(f.Id, out var node))
                {
                    // 设施与地面分开排序，局部补画地板不能盖住已存在的门和高草。
                    var lowerRoot = new Node2D { Name = $"FacilityLower_{f.Id}", ZIndex = f.IsChest ? 0 : 1 };
                    var lowerSprite = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
                    lowerRoot.AddChild(lowerSprite);
                    (f.IsChest ? _itemLayer : _groundLayer).AddChild(lowerRoot);

                    var upperRoot = new Node2D { Name = $"FacilityUpper_{f.Id}", ZIndex = 1 };
                    var upperSprite = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
                    upperRoot.AddChild(upperSprite);
                    _upperWallLayer.AddChild(upperRoot);

                    node = new FacilityVisual
                    {
                        LowerRoot = lowerRoot,
                        LowerSprite = lowerSprite,
                        UpperRoot = upperRoot,
                        UpperSprite = upperSprite,
                        Instance = f
                    };
                    _facilityNodes[f.Id] = node;
                }

                if (f.MimicId != null) _disguises.Add(node);
                bool isSidewaysDoor = IsSidewaysDoorCell(map, p);
                bool isOpenDoor = isSidewaysDoor && map[p] == TerrainType.OpenDoor;

                // 横向夹墙门：开启时隐藏纯门板（仅留门垫与门框），关闭/上锁/水晶时显示解耦后的 16×32 纯侧门门板；可见度由顶层迷雾遮罩统一处理。
                node.LowerRoot.Visible = !isOpenDoor;
                node.LowerSprite.Modulate = Colors.White;
                node.UpperSprite.Modulate = Colors.White;

                if (!isOpenDoor)
                {
                    var (spriteId, frame) = f.ResolveVisual(_terrainSheet!);
                    if (_app.Data.Database.Sprites.TryGet(spriteId, out var sheet)
                        && _app.Textures.GetNamedFrame(sheet, frame) is { } frameTex)
                    {
                        var tf = SpriteTransformMath.Compute(sheet, sheet.FrameWidth, sheet.FrameHeight, TileSizePx);
                        var scale = new Vector2((float)tf.ScaleX, (float)tf.ScaleY);

                        if (sheet.FrameWidth == 16 && sheet.FrameHeight == 32)
                        {
                            // 严格对照原版 DungeonTerrainTilemap + DungeonWallsTilemap：
                            // 下半 16x16 放在地面层（永远在角色脚底之下），上半 16x16 遮檐放在上层墙体（只遮挡北邻格角色）。
                            float cellX = f.Position.X * TileSizePx;
                            float cellY = f.Position.Y * TileSizePx;
                            node.LowerRoot.Position = new Vector2(cellX, cellY);
                            node.LowerSprite.Position = Vector2.Zero;
                            node.LowerSprite.Scale = scale;
                            node.LowerSprite.Texture = SliceVerticalHalf(frameTex, upperHalf: false);

                            node.UpperRoot.Position = new Vector2(cellX, cellY - TileSizePx);
                            node.UpperSprite.Position = Vector2.Zero;
                            node.UpperSprite.Scale = scale;
                            node.UpperSprite.Texture = SliceVerticalHalf(frameTex, upperHalf: true);
                            node.UpperRoot.Visible = true;
                        }
                        else
                        {
                            ApplyTransform(node.LowerRoot, node.LowerSprite, f.Position, sheet, ySortBiasPx: 0f);
                            if (f.IsChest && node.LowerSprite.Texture == null)
                            {
                                node.ChestHeight = frameTex.GetHeight();
                                ItemSprite2D.AttachShadow(node.LowerSprite, frameTex);
                            }
                            node.LowerSprite.Texture = frameTex;
                            node.LowerSprite.Offset = Vector2.Zero;
                            node.UpperRoot.Visible = false;
                        }
                    }
                    else
                    {
                        node.UpperRoot.Visible = false;
                    }
                }
                else
                {
                    node.UpperRoot.Visible = false;
                }
            }
        }

        foreach (string stale in _facilityNodes.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            _facilityNodes[stale].LowerRoot.Hide();
            _facilityNodes[stale].LowerRoot.QueueFree();
            _facilityNodes[stale].UpperRoot.QueueFree();
            _facilityNodes.Remove(stale);
        }
    }

    private static Texture2D SliceVerticalHalf(Texture2D frameTex, bool upperHalf)
    {
        if (frameTex is AtlasTexture at)
        {
            float halfH = at.Region.Size.Y * 0.5f;
            float y = upperHalf ? at.Region.Position.Y : at.Region.Position.Y + halfH;
            return new AtlasTexture
            {
                Atlas = at.Atlas,
                Region = new Rect2(at.Region.Position.X, y, at.Region.Size.X, halfH)
            };
        }

        var size = frameTex.GetSize();
        float halfTexH = size.Y * 0.5f;
        return new AtlasTexture
        {
            Atlas = frameTex,
            Region = new Rect2(0f, upperHalf ? 0f : halfTexH, size.X, halfTexH)
        };
    }

    /// <summary>生成、丢弃和读档的物品共用独立地面层。新物品追加到拾取队尾，绘制在同格已有物品下方。</summary>
    /// <param name="map">当前楼层，地面物品按拾取顺序排列。</param>
    private void SyncGroundItems(LevelMap map)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var gi in map.GroundItems)
        {
            seen.Add(gi.ItemInstanceId);
            var inst = _session!.GroundItem(gi.ItemInstanceId);
            if (!_itemNodes.TryGetValue(gi.ItemInstanceId, out var node))
            {
                node = new ItemSprite2D
                {
                    Name = $"Item_{gi.ItemInstanceId}",
                    OnEmitTwinkle = (pos, kind) =>
                    {
                        if (_session != null && _session.Hero.FieldOfView.Contains(WorldToGrid(pos)))
                            _particles.EmitParticle(pos, kind, 1);
                    }
                };
                _itemLayer.AddChild(node);
                _itemLayer.MoveChild(node, 0);
                _itemNodes[gi.ItemInstanceId] = node;
            }

            node.Visible = map.Explored[map.Index(gi.Position)];
            node.Position = GridToWorldCenter(gi.Position);
            node.BindItem(inst, TileSizePx);
        }

        foreach (string stale in _itemNodes.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            _itemNodes[stale].Hide();
            _itemNodes[stale].QueueFree();
            _itemNodes.Remove(stale);
        }
    }

    private void SyncActors(LevelMap map)
    {
        var activeIds = new HashSet<string>(StringComparer.Ordinal) { _session!.Hero.Id };
        SyncOneActor(_session.Hero, visible: true);
        foreach (var mob in _session.Mobs)
        {
            activeIds.Add(mob.Id);
            bool visible = mob.IsAlive && _session.Hero.FieldOfView.Contains(mob.Position);
            SyncOneActor(mob, visible);
        }

        foreach (var (id, vis) in _actorNodes.ToArray())
        {
            if (vis.IsDying) continue;

            if (!activeIds.Contains(id) || !vis.Actor.IsAlive)
            {
                if (vis.Root.Visible)
                {
                    float delay = _sequenceQueue.CurrentFlightDelay;
                    if (delay > 0.005f)
                    {
                        vis.IsDying = true;
                        _sequenceQueue.ScheduleImpact(delay, () =>
                        {
                            if (_actorNodes.TryGetValue(id, out var targetVis) && IsInstanceValid(targetVis.Root))
                                TriggerDeathAnimation(id, targetVis);
                        });
                    }
                    else
                    {
                        TriggerDeathAnimation(id, vis);
                    }
                }
                else
                {
                    vis.Root.QueueFree();
                    _actorNodes.Remove(id);
                }
            }
        }
    }

    private void SyncOneActor(Character actor, bool visible)
    {
        string? sheetId = actor.Def.SpriteSheetId;
        if (string.IsNullOrWhiteSpace(sheetId) || !_app.Data.Database.Sprites.TryGet(sheetId, out var sheet))
            return;

        if (!_actorNodes.TryGetValue(actor.Id, out var vis))
        {
            var root = new Node2D { Name = $"Actor_{actor.Id}" };
            if (_shadowTexture != null)
            {
                var shadow = new Sprite2D
                {
                    Texture = _shadowTexture,
                    Position = new Vector2(0f, -DefaultPerspectiveRaise * TileSizePx - 1f),
                    Scale = new Vector2(2.6f, 1.4f),
                    Modulate = new Color(1f, 1f, 1f, 0.5f),
                    ZIndex = -1,
                    TextureFilter = TextureFilterEnum.Nearest
                };
                root.AddChild(shadow);
            }

            var sprite = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
            root.AddChild(sprite);
            _ySortLayer.AddChild(root);

            var tf = SpriteTransformMath.Compute(sheet, sheet.FrameWidth, sheet.FrameHeight, TileSizePx);
            // 将 CharSprite.perspectiveRaise = 6px 加在角色精灵局部偏移，而保持 YSort 根节点在格底，避免同格排序错位。
            var offset = new Vector2((float)tf.OriginOffsetPxX, (float)tf.OriginOffsetPxY - DefaultPerspectiveRaise * TileSizePx);
            sprite.Position = offset;
            sprite.Scale = new Vector2((float)tf.ScaleX, (float)tf.ScaleY);
            sprite.Texture = actor is Mob ? _app.MobSprites.Frame(sheet) : _app.Textures.GetIdleFrame(sheet);
            root.Position = AnchorForActor(actor.Position, sheet);

            ColorRect? healthBg = null;
            ColorRect? healthFill = null;
            float healthBarWidth = 0f;
            if (actor is Mob)
            {
                float spriteW = sheet.FrameWidth * (float)tf.ScaleX;
                healthBarWidth = MathF.Max(4f, MathF.Round(spriteW * (4f / 6f)));
                float barX = offset.X + MathF.Round(spriteW / 6f);
                float barY = offset.Y - 2f;

                healthBg = new ColorRect
                {
                    Color = new Color(0.8f, 0f, 0f, 1f),
                    Position = new Vector2(barX, barY),
                    Size = new Vector2(healthBarWidth, 1f),
                    ZIndex = 3,
                    Visible = false,
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                healthFill = new ColorRect
                {
                    Color = new Color(0f, 0.933f, 0f, 1f),
                    Position = Vector2.Zero,
                    Size = new Vector2(healthBarWidth, 1f),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                healthBg.AddChild(healthFill);
                root.AddChild(healthBg);
            }

            vis = new ActorVisual
            {
                Root = root,
                Sprite = sprite,
                Actor = actor,
                Sheet = sheet,
                LogicalCell = actor.Position,
                BaseSpriteOffset = offset,
                HealthBarBg = healthBg,
                HealthBarFill = healthFill,
                HealthBarWidth = healthBarWidth
            };
            _actorNodes[actor.Id] = vis;
        }

        if (vis.IsDying) return;

        vis.Root.Visible = visible && actor.IsAlive;
        if (actor is Hero) SyncHalo(vis);

        // 当位移补间不在运行且逻辑坐标已发生差异（例如刚读档/切层瞬移）时直接对齐。
        if (vis.MoveTween is not { } mt || !mt.IsRunning())
        {
            vis.LogicalCell = actor.Position;
            vis.Root.Position = AnchorForActor(actor.Position, vis.Sheet);
        }

        if (actor is Mob mob)
        {
            if (mob.IsCharging) SetActorAnim(actor.Id, SpriteKeys.Pump);
            else if (mob.SummonAt != null) SetActorAnim(actor.Id, SpriteKeys.Charging);
            else if (vis.Anim is SpriteKeys.Pump or SpriteKeys.Charging) SetActorAnim(actor.Id, SpriteKeys.Idle);
            UpdateMobHealthBar(vis);
        }
        if (vis.Root.Visible) SyncEmotion(vis);
    }

    /// <summary>原版 TorchHalo 随角色中心移动，半秒展开，熄灭后再扩至两倍半径并在一秒内淡出。</summary>
    private static void SyncHalo(ActorVisual vis)
    {
        var def = vis.Actor.Buffs.Select(b => b.Def.Halo).FirstOrDefault(h => h != null);
        if (def == null)
        {
            if (vis.Halo is not {} old) return;
            vis.Halo = null;
            var fade = old.CreateTween();
            fade.TweenProperty(old, "scale", Vector2.One * 2, 1);
            fade.Parallel().TweenProperty(old, "modulate:a", 0f, 1);
            fade.TweenCallback(Callable.From(old.QueueFree));
            return;
        }
        if (vis.Halo != null) return;
        // 原版 Halo 用 64 个透明度为 8/255 的同心圆叠出径向渐变。
        var gradient = new Gradient();
        gradient.SetColor(1, new Color(Colors.White, 0));
        for (int i = 0; i < 64; i++)
        {
            var color = new Color(Colors.White, 1 - MathF.Pow(1 - 8f / 255, 64 - i));
            if (i == 0) gradient.SetColor(0, color);
            else gradient.AddPoint(i / 64f, color);
        }
        int diameter = Math.Max(1, Mathf.RoundToInt(2 * def.Radius));
        var halo = new Sprite2D
        {
            Position = vis.Sprite.Position + vis.Sprite.GetRect().GetCenter() * vis.Sprite.Scale,
            ZIndex = 3, Scale = Vector2.Zero, Modulate = new Color(Color.FromHtml(def.Color), 0),
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            Texture = new GradientTexture2D
            {
                Gradient = gradient, Width = diameter, Height = diameter,
                Fill = GradientTexture2D.FillEnum.Radial, FillFrom = Vector2.One / 2, FillTo = new Vector2(1, 0.5f)
            }
        };
        vis.Root.AddChild(halo);
        vis.Halo = halo;
        var grow = halo.CreateTween();
        grow.TweenProperty(halo, "scale", Vector2.One, 0.5);
        grow.Parallel().TweenProperty(halo, "modulate:a", def.Brightness, 0.5);
    }

    private void OnEntityMoved(MoveEvent e)
    {
        if (!_actorNodes.TryGetValue(e.EntityId, out var vis) || vis.IsDying)
        {
            RefreshDynamicState();
            return;
        }

        int dx = e.To.X - e.From.X;
        if (dx < 0) vis.Sprite.FlipH = true;
        else if (dx > 0) vis.Sprite.FlipH = false;

        vis.LogicalCell = e.To;
        vis.MoveTween?.Kill();
        SetActorAnim(e.EntityId, SpriteKeys.Run);

        if (_session != null && e.StepTerrain is {} terrain)
        {
            if (vis.Root.Visible && _session.Map[e.From].IsWater())
                _particles.EmitRipple(GridToWorldCenter(e.From));
            if (terrain == TerrainType.HighGrass && _session.Hero.FieldOfView.Contains(e.To))
                _particles.EmitParticle(GridToWorldCenter(e.To), ParticleKind.Leaf, 4);
        }

        var targetPos = AnchorForActor(e.To, vis.Sheet);
        var tween = CreateTween();
        tween.SetTrans(Tween.TransitionType.Linear);
        tween.TweenProperty(vis.Root, "position", targetPos, MoveTweenDuration);
        tween.TweenCallback(Callable.From(() =>
        {
            bool heroStillBusy = _session != null && e.EntityId == _session.Hero.Id && _sequenceQueue.IsHeroAnimating;
            if (IsInstanceValid(vis.Root) && vis.MoveTween == tween && !heroStillBusy && vis.Anim == SpriteKeys.Run)
                SetActorAnim(e.EntityId, SpriteKeys.Idle);
        }));
        vis.MoveTween = tween;

        if (_session != null && e.EntityId == _session.Hero.Id)
            _sequenceQueue.BeginHeroAnimation(MoveTweenDuration);

        RefreshDynamicState();
    }

    private void OnCombat(CombatEvent e)
    {
        bool isMelee = string.Equals(e.AttackKind, "melee", StringComparison.OrdinalIgnoreCase);
        if (isMelee && _actorNodes.TryGetValue(e.AttackerId, out var attackerVis) && !attackerVis.IsDying)
        {
            Vector2 dir = Vector2.Right;
            if (_actorNodes.TryGetValue(e.TargetId, out var targetVis))
            {
                var delta = targetVis.Root.Position - attackerVis.Root.Position;
                if (delta.X < -1f) attackerVis.Sprite.FlipH = true;
                else if (delta.X > 1f) attackerVis.Sprite.FlipH = false;
                if (delta.LengthSquared() > 0.01f)
                    dir = delta.Normalized();
            }

            if (attackerVis.Actor is Mob m && m.IsCharging && visOrChargeAnimExists(attackerVis))
                SetActorAnim(e.AttackerId, SpriteKeys.PumpAttack);
            else
                SetActorAnim(e.AttackerId, SpriteKeys.Attack);

            attackerVis.AttackTween?.Kill();
            var lungePos = attackerVis.BaseSpriteOffset + dir * 4f;
            var tween = CreateTween();
            tween.TweenProperty(attackerVis.Sprite, "position", lungePos, 0.06).SetTrans(Tween.TransitionType.Quad);
            tween.TweenProperty(attackerVis.Sprite, "position", attackerVis.BaseSpriteOffset, 0.09).SetTrans(Tween.TransitionType.Quad);
            attackerVis.AttackTween = tween;

            if (_session != null && e.AttackerId == _session.Hero.Id)
                _sequenceQueue.BeginHeroAnimation(0.15f);
        }
        else if (_actorNodes.TryGetValue(e.AttackerId, out var rangedVis) && !rangedVis.IsDying
            && _actorNodes.TryGetValue(e.TargetId, out var tVis))
        {
            if (e.AttackKind == AttackKinds.Lightning && rangedVis.Actor is Mob) SetActorAnim(e.AttackerId, SpriteKeys.Zap);
            var delta = tVis.Root.Position - rangedVis.Root.Position;
            if (delta.X < -1f) rangedVis.Sprite.FlipH = true;
            else if (delta.X > 1f) rangedVis.Sprite.FlipH = false;
        }

        float delay = _sequenceQueue.CurrentFlightDelay;
        if (!e.Hit)
        {
            _sequenceQueue.ScheduleImpact(delay, () =>
                SpawnFloatingText(e.TargetId, _app.Text("ui.combat.miss"), new Color(0.95f, 0.9f, 0.5f)));
        }
        else if (e.SurpriseAttack)
        {
            _sequenceQueue.ScheduleImpact(delay, () => SpawnSurpriseIndicator(e.TargetId));
        }
    }

    private void SpawnSurpriseIndicator(string targetId)
    {
        if (!_actorNodes.TryGetValue(targetId, out var vis) || !vis.Root.Visible) return;

        var center = vis.Sprite.ToGlobal(vis.Sprite.GetRect().GetCenter());
        _vanillaFx.SpawnSurprise(_ySortLayer, _ySortLayer.ToLocal(center));
    }

    private void OnHealthChanged(HealthChangedEvent e)
    {
        if (e.Delta < 0)
        {
            float delay = _sequenceQueue.CurrentFlightDelay;
            bool passiveCause = IsPassiveDamageCause(e.Cause);
            _sequenceQueue.ScheduleImpact(delay, () =>
            {
                if (!passiveCause) FlashActor(e.ActorId, new Color(1.4f, 0.35f, 0.35f));
                SpawnFloatingText(
                    e.ActorId,
                    Math.Abs(e.Delta).ToString(),
                    new Color(1f, 0.35f, 0.35f),
                    ResolveDamageIcon(e.Cause));
                if (!passiveCause && _actorNodes.TryGetValue(e.ActorId, out var vis) && vis.Root.Visible)
                    _particles.EmitParticle(vis.Root.Position + new Vector2(0f, -6f), ParticleKind.Blood, 6);
                if (_actorNodes.TryGetValue(e.ActorId, out var targetVis))
                    UpdateMobHealthBar(targetVis);
            });
            return;
        }
        else if (e.Delta > 0)
        {
            // 原版自然回血静默生效；饱腹仅飘绿色回复数字，其余治疗才会生成绿色星点粒子。
            if (e.Cause != BaseBuffIds.NaturalRecovery)
            {
                SpawnFloatingText(
                    e.ActorId,
                    e.Delta.ToString(),
                    new Color(0.45f, 1f, 0.55f),
                    FloatingTextIcon.Healing);
                if (e.Cause != BaseBuffIds.WellFed && _actorNodes.TryGetValue(e.ActorId, out var vis) && vis.Root.Visible)
                    _particles.EmitSpeck(vis.Root.Position + new Vector2(0f, -8f), SpeckType.Healing, 3);
            }
        }

        if (_actorNodes.TryGetValue(e.ActorId, out var tv))
            UpdateMobHealthBar(tv);
    }

    /// <summary>持续状态与环境毒气/火焰仅提示扣血图标，不触发受击红闪与喷血。</summary>
    private bool IsPassiveDamageCause(string cause) =>
        cause is "toxic_gas" or "fire"
        || (!string.IsNullOrEmpty(cause) && (_session?.Database.Buffs.TryGet(cause, out _) ?? false));

    private static FloatingTextIcon ResolveDamageIcon(string cause)
    {
        if (string.IsNullOrEmpty(cause)) return FloatingTextIcon.PhysDmg;
        if (cause.Equals(BaseBuffIds.Starving, StringComparison.OrdinalIgnoreCase)
            || cause.Contains("hunger", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Hunger;
        if (cause.Equals(BaseBuffIds.Bleeding, StringComparison.OrdinalIgnoreCase)
            || cause.Contains("bleed", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Bleeding;
        if (cause.Equals(BaseBuffIds.Ooze, StringComparison.OrdinalIgnoreCase)
            || cause.Contains("ooze", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Ooze;
        if (cause.Contains("toxic", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Toxic;
        if (cause.Contains("burn", StringComparison.OrdinalIgnoreCase)
            || cause.Contains("fire", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Burning;
        if (cause.Contains("frost", StringComparison.OrdinalIgnoreCase)
            || cause.Contains("chill", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Frost;
        if (cause.Contains("shock", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Shocking;
        if (cause.Contains("poison", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Poison;
        if (cause.Contains("corrosion", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.Corrosion;
        if (cause.Contains("magic", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.MagicDmg;
        if (cause.Equals("trap", StringComparison.OrdinalIgnoreCase))
            return FloatingTextIcon.PhysDmgNoBlock;
        return FloatingTextIcon.PhysDmg;
    }

    private void TriggerDeathAnimation(string actorId, ActorVisual vis)
    {
        vis.IsDying = true;
        if (vis.EmotionIcon != null) vis.EmotionIcon.Visible = false;
        if (vis.HealthBarBg != null) vis.HealthBarBg.Visible = false;
        vis.MoveTween?.Kill();
        vis.AttackTween?.Kill();
        SetActorAnim(actorId, SpriteKeys.Die);
        _particles.EmitParticle(vis.Root.Position + new Vector2(0f, -6f), ParticleKind.Blood, 10);

        var tween = CreateTween();
        tween.TweenInterval(0.18);
        tween.TweenProperty(vis.Root, "modulate:a", 0f, 0.28);
        tween.TweenCallback(Callable.From(() =>
        {
            if (IsInstanceValid(vis.Root)) vis.Root.QueueFree();
            _actorNodes.Remove(actorId);
        }));
    }

    /// <summary>核心已结算开箱，画面保留闭合的箱子，等英雄面向箱子完成整段操作。</summary>
    /// <param name="position">开箱目标格。</param>
    private void BeginChestOpening(GridPoint position)
    {
        if (_session == null) return;
        var hero = _session.Hero;
        if (_actorNodes.TryGetValue(hero.Id, out var vis) && position.X != hero.Position.X)
            vis.Sprite.FlipH = position.X < hero.Position.X;
        PlayHeroAnim(SpriteKeys.Operate);
        _sequenceQueue.BeginHeroAnimation(GetAnimDuration(hero.Id, SpriteKeys.Operate));
        if (IsHeroAnimating) _openingChest = position;
        else FinishChestOpening(position);
    }

    /// <summary>在世界回合开始前将箱体换成物品堆。同格已有物品保持静止，整堆只播一次落地音效。</summary>
    /// <param name="position">箱子所在格。</param>
    private void FinishChestOpening(GridPoint position)
    {
        _openingChest = null;
        if (_session == null) return;
        if (_actorNodes.TryGetValue(_session.Hero.Id, out var hero) && hero.Anim == SpriteKeys.Operate)
            PlayHeroAnim(SpriteKeys.Idle);
        var map = _session.Map;
        var contents = map.GroundItems.Where(i => i.Position == position && !_itemNodes.ContainsKey(i.ItemInstanceId)).ToArray();
        RefreshDynamicState();
        if (contents.Length == 0) return;

        var center = GridToWorldCenter(position);
        if (_session.GroundItem(contents[0].ItemInstanceId).Def.Id == BaseItemIds.Gold)
        {
            _particles.EmitSpeck(center, SpeckType.Coin, 5);
            AudioManager.Instance?.PlaySfx(BaseSoundIds.Gold, pitchScale: (float)GD.RandRange(0.9, 1.1));
        }
        for (int i = 0; i < contents.Length; i++)
        {
            if (_itemNodes.TryGetValue(contents[i].ItemInstanceId, out var node))
                node.PlayDrop(i == 0 ? OnLanded : null);
        }

        void OnLanded()
        {
            if (_session?.Map != map || !map.GroundItems.Contains(contents[0])) return;
            var ground = map.GroundAt(position);
            if (ground.IsWater())
            {
                _particles.EmitRipple(center);
                AudioManager.Instance?.PlaySfx(BaseSoundIds.Water, pitchScale: (float)GD.RandRange(1.0, 1.45));
            }
            else
            {
                AudioManager.Instance?.PlaySfx(ground == TerrainType.Grass ? BaseSoundIds.Grass : BaseSoundIds.Step,
                    pitchScale: (float)GD.RandRange(1.16, 1.25));
            }
        }
    }

    public void PlayHeroAnim(string animName)
    {
        if (_session != null)
            SetActorAnim(_session.Hero.Id, animName);
    }

    public void SetSleeping(bool sleeping)
    {
        _isHeroSleeping = sleeping;
        if (_session != null && _actorNodes.TryGetValue(_session.Hero.Id, out var vis))
            SyncEmotion(vis);
    }

    /// <summary>每个角色只显示一个表情。图标跟随精灵移动，以原始像素尺寸锚定在右上角。</summary>
    /// <param name="vis">已同步视野与行动状态的角色。</param>
    private void SyncEmotion(ActorVisual vis)
    {
        UiIcon? emotion = vis.Actor switch
        {
            Hero { IsAlive: true } when _isHeroSleeping => UiIcon.Sleep,
            Mob { IsSleeping: true } => UiIcon.Sleep,
            Mob { Reaction: MobReaction.Alert } => UiIcon.Alert,
            Mob { Reaction: MobReaction.Lost } => UiIcon.Lost,
            _ => null
        };
        if (vis.Emotion == emotion) return;
        vis.Emotion = emotion;
        if (emotion == null || PixelUiFactory.GetIcon(emotion.Value, scale: 1) is not { } texture)
        {
            if (vis.EmotionIcon != null) vis.EmotionIcon.Visible = false;
            return;
        }

        if (vis.EmotionIcon == null)
        {
            vis.EmotionIcon = new Sprite2D { Centered = false, ZAsRelative = false, ZIndex = _fxLayer.ZIndex };
            vis.Sprite.AddChild(vis.EmotionIcon);
        }

        var icon = vis.EmotionIcon;
        icon.Visible = true;
        icon.Texture = texture;
        var size = texture.GetSize();
        var pivot = emotion == UiIcon.Sleep ? size / 2f : new Vector2(2.5f, size.Y - 2.5f);
        var rect = vis.Sprite.GetRect();
        icon.Offset = -pivot;
        icon.Position = new Vector2(rect.End.X, rect.Position.Y)
            + (pivot - new Vector2(size.X / 2f, size.Y)) / vis.Sprite.Scale;
        vis.EmotionPhase = Random.Shared.NextSingle();
        PulseEmotion(vis, 0f);
    }

    /// <summary>复现原版表情的随机初始大小和往复缩放，抵消高清精灵的父节点缩放。</summary>
    /// <param name="vis">当前有表情的角色。</param>
    /// <param name="dt">帧间隔，初次显示时传零。</param>
    private static void PulseEmotion(ActorVisual vis, float dt)
    {
        if (vis.EmotionIcon == null) return;
        var (amplitude, speed) = vis.Emotion switch
        {
            UiIcon.Sleep => (0.2f, 0.5f),
            UiIcon.Alert => (0.3f, 2f),
            _ => (0.25f, 1f)
        };
        vis.EmotionPhase = (vis.EmotionPhase + dt * speed / amplitude) % 2f;
        float scale = 1f + amplitude * Mathf.PingPong(vis.EmotionPhase, 1f);
        vis.EmotionIcon.Scale = Vector2.One * scale / vis.Sprite.Scale;
    }

    public void ShowHeroStatus(string key)
    {
        if (_session != null) SpawnFloatingText(_session.Hero.Id, _app.Text(key), Colors.White);
    }

    private void OnSearchPerformed(SearchPerformedEvent ev)
    {
        PlayHeroAnim(SpriteKeys.Operate);
        _sequenceQueue.BeginHeroAnimation(0.22f);
        ShowHeroStatus("ui.search.status");
        foreach (var cell in ev.CheckedCells)
        {
            var d = cell - ev.Origin;
            float dist = MathF.Sqrt(d.X * d.X + d.Y * d.Y);
            float delay = dist > 1f ? MathF.Pow(dist - 1f, 0.67f) / 10f : 0f;
            _particles.EmitCheckedCell(GridToWorldCenter(cell), delay);
        }
    }

    private void OnProjectileFired(ProjectileFiredEvent ev)
    {
        if (_session == null) return;
        float heroCastDur = 0f;
        if (ev.SourceId == _session.Hero.Id && ev.Kind != ProjectileKinds.ThrowReturn)
        {
            if (_actorNodes.TryGetValue(_session.Hero.Id, out var heroVis))
            {
                int dx = ev.To.X - ev.From.X;
                if (dx < 0) heroVis.Sprite.FlipH = true;
                else if (dx > 0) heroVis.Sprite.FlipH = false;
            }
            PlayHeroAnim(SpriteKeys.Zap);
            heroCastDur = MathF.Min(GetAnimDuration(_session.Hero.Id, SpriteKeys.Zap), 0.25f);
        }

        Vector2 fromWorld = GridToWorldCenter(ev.From);
        Vector2 toWorld = GridToWorldCenter(ev.To);

        if (ev.Kind is ProjectileKinds.Throw or ProjectileKinds.ThrowReturn or ProjectileKinds.TrapDart)
        {
            float startDelay = ev.Kind == ProjectileKinds.TrapDart ? _sequenceQueue.CurrentFlightDelay : 0f;
            float dur = _vanillaFx.SpawnMissileFlight(_fxLayer, ev.ItemDefId, fromWorld, toWorld,
                _session.IdentificationState.GetAppearanceKey(ev.ItemDefId), ev.Visual, startDelay);
            if (ev.Kind is ProjectileKinds.Throw or ProjectileKinds.TrapDart)
            {
                float totalDur = startDelay + dur;
                _sequenceQueue.BeginFlight(totalDur);
                if (heroCastDur > 0f)
                    _sequenceQueue.BeginHeroAnimation(MathF.Max(totalDur, heroCastDur));
            }
        }
        else
        {
            float dur = _vanillaFx.SpawnMagicMissile(_fxLayer, _particles, ev.ItemDefId, fromWorld, toWorld, ev.Kind);
            _sequenceQueue.BeginFlight(dur);
            if (heroCastDur > 0f)
                _sequenceQueue.BeginHeroAnimation(MathF.Max(dur, heroCastDur));
        }
    }

    private void OnItemVisualAction(ItemVisualActionEvent ev)
    {
        if (_session == null) return;
        Vector2 pos = GridToWorldCenter(ev.Position);
        if (ev.ActorId == _session.Hero.Id && ev.ActionKind != ItemActionKinds.Shatter)
        {
            string anim = ev.ActionKind switch
            {
                ItemActionKinds.Read => SpriteKeys.Read,
                ItemActionKinds.Zap => SpriteKeys.Zap,
                _ => SpriteKeys.Operate
            };
            PlayHeroAnim(anim);
            if (_sequenceQueue.CurrentFlightDelay <= 0.005f)
                _sequenceQueue.BeginHeroAnimation(MathF.Min(GetAnimDuration(_session.Hero.Id, anim), 0.28f));
        }

        if (ev.ItemDefId == BaseItemIds.Torch && _actorNodes.TryGetValue(ev.ActorId, out var bearer))
        {
            var kind = bearer.Actor.Buffs.Any(b => b.Def.Id == BaseBuffIds.Light) ? ParticleKind.Flame : ParticleKind.Shadow;
            var burst = bearer.Root.CreateTween();
            for (int i = 0; i < 3; i++)
                burst.TweenCallback(Callable.From(() => _particles.EmitParticle(
                    ToLocal(bearer.Sprite.ToGlobal(bearer.Sprite.GetRect().GetCenter())), kind, 1))).SetDelay(0.2);
        }
        switch (ev.ActionKind)
        {
            case ItemActionKinds.Identify:
                _particles.EmitSpeck(pos + new Vector2(0f, -10f), SpeckType.Question, 3);
                _particles.EmitParticle(pos + new Vector2(0f, -6f), ParticleKind.Spark, 6);
                break;
            case "enchant":
            case "upgrade":
                _particles.EmitParticle(pos + new Vector2(0f, -6f), ParticleKind.Energy, 10);
                break;
            case "transmute":
                _particles.EmitSpeck(pos + new Vector2(0f, -8f), SpeckType.Change, 5);
                break;
            case "blink":
            case "teleport":
                _particles.EmitSpeck(pos + new Vector2(0f, -6f), SpeckType.Light, 6);
                break;
            case "lullaby":
                _particles.EmitSpeck(pos + new Vector2(0f, -8f), SpeckType.Note, 6);
                break;
            case "curse":
                _particles.EmitParticle(pos + new Vector2(0f, -6f), ParticleKind.Shadow, 8);
                break;
            case "summon":
                _particles.EmitSpeck(pos, SpeckType.Wool, 6);
                break;
        }
    }

    /// <summary>
    /// 陷阱被触发瞬间先切换为已触发贴图，再播放陷阱自身特效（对齐原版 Trap.trigger）：
    /// 踩踏等无前序弹道场景立即切图；远程投掷触发则推迟至投掷物落地帧同步切图与落地物品。
    /// </summary>
    private void OnTrapTriggered(TrapTriggeredEvent ev)
    {
        if (_session == null) return;
        float triggerDelay = _sequenceQueue.CurrentFlightDelay;
        if (triggerDelay <= 0.005f)
        {
            SyncTrap(_session.Map, ev.Position);
            return;
        }
        int expectedDepth = _session.Map.Depth;
        GridPoint pos = ev.Position;
        _sequenceQueue.ScheduleImpact(triggerDelay, () =>
        {
            if (_session == null || _loadedDepth != expectedDepth) return;
            SyncTrap(_session.Map, pos);
            SyncGroundItems(_session.Map);
        });
    }

    private void OnBeamVisual(BeamVisualEvent ev)
    {
        Color tint = HtmlOrDefault(ev.ColorHex, new Color(1f, 0.96f, 0.65f));
        Vector2 fromWorld = GridToWorldCenter(ev.From);
        Vector2 toWorld = GridToWorldCenter(ev.To);
        float startDelay = _sequenceQueue.CurrentFlightDelay;
        if (startDelay > 0.005f)
        {
            _sequenceQueue.BeginFlight(startDelay + 0.16f);
            _sequenceQueue.ScheduleImpact(startDelay, () =>
                _vanillaFx.SpawnBeam(_fxLayer, fromWorld, toWorld, ev.BeamKind, tint));
            return;
        }
        float dur = _vanillaFx.SpawnBeam(_fxLayer, fromWorld, toWorld, ev.BeamKind, tint);
        _sequenceQueue.BeginFlight(dur);
    }

    private void OnLightningArcs(LightningArcsEvent ev)
    {
        if (ev.Arcs.Count == 0) return;
        var mapped = ev.Arcs.Select(a => (GridToWorldCenter(a.From), GridToWorldCenter(a.To))).ToArray();
        float startDelay = _sequenceQueue.CurrentFlightDelay;
        if (startDelay > 0.005f)
        {
            _sequenceQueue.BeginFlight(startDelay + 0.16f);
            _sequenceQueue.ScheduleImpact(startDelay, () =>
                _vanillaFx.SpawnLightning(_fxLayer, _particles, mapped));
            return;
        }
        float dur = _vanillaFx.SpawnLightning(_fxLayer, _particles, mapped);
        _sequenceQueue.BeginFlight(dur);
    }

    private void OnConeVisual(ConeVisualEvent ev)
    {
        var centers = ev.Cells.Select(GridToWorldCenter).ToArray();
        _sequenceQueue.ScheduleImpact(_sequenceQueue.CurrentFlightDelay, () =>
            _vanillaFx.SpawnConeFx(_particles, centers, ev.ConeKind));
    }

    private void OnExplosionVisual(ExplosionVisualEvent ev)
    {
        Vector2 center = GridToWorldCenter(ev.Center);
        _sequenceQueue.ScheduleImpact(_sequenceQueue.CurrentFlightDelay, () =>
            _vanillaFx.SpawnBlastWave(_fxLayer, _particles, center, ev.Kind));
    }

    private void OnChainsVisual(ChainsVisualEvent ev)
    {
        float dur = _vanillaFx.SpawnChains(_fxLayer, GridToWorldCenter(ev.From), GridToWorldCenter(ev.To));
        _sequenceQueue.BeginFlight(dur);
    }

    private void OnSplashVisual(SplashVisualEvent ev)
    {
        Vector2 center = GridToWorldCenter(ev.Center);
        Color col = HtmlOrDefault(ev.ColorHex, new Color(0.55f, 0.88f, 1f));
        _sequenceQueue.ScheduleImpact(_sequenceQueue.CurrentFlightDelay, () =>
            _vanillaFx.SpawnSplash(_fxLayer, center, col, ev.Count));
    }

    private void OnScreenFlash(ScreenFlashEvent ev)
    {
        Color col = HtmlOrDefault(ev.ColorHex, Colors.White);
        _vanillaFx.SpawnScreenFlash(this, col, ev.Duration);
    }

    private void OnSpellSprite(SpellSpriteEvent ev)
    {
        if (_actorNodes.TryGetValue(ev.ActorId, out var vis))
            _vanillaFx.SpawnSpellSprite(_fxLayer, vis.Root.Position, ev.IconKey);
    }

    private void OnFlareVisual(FlareVisualEvent ev)
    {
        Color col = HtmlOrDefault(ev.ColorHex, Colors.White);
        Vector2 center = GridToWorldCenter(ev.Center);
        _sequenceQueue.ScheduleImpact(_sequenceQueue.CurrentFlightDelay, () =>
            _vanillaFx.SpawnWorldFlare(_fxLayer, center, ev.Rays, ev.Radius, ev.Duration, col));
    }

    private void OnEnchantmentTriggered(EnchantmentTriggeredEvent ev)
    {
        if (_session == null) return;
        float delay = _sequenceQueue.CurrentFlightDelay;
        _sequenceQueue.ScheduleImpact(delay, () =>
        {
            if (_app.Data.Database.Enchantments.TryGet(ev.EnchantmentId, out var ench))
            {
                Color col = ench.IsCurse
                    ? new Color(1f, 0.40f, 0.55f)
                    : HtmlOrDefault(ench.ColorHex, new Color(0.65f, 0.90f, 1f));
                SpawnFloatingText(ev.TargetId, _app.Text(ench.NameKey), col);
            }
            if (_actorNodes.TryGetValue(ev.TargetId, out var vis) && vis.Root.Visible)
            {
                ParticleKind kind = ev.Kind is "weapon_enchant" or "weapon"
                    ? ResolveEnchantParticleKind(ev.EnchantmentId)
                    : ParticleKind.Energy;
                _particles.EmitParticle(vis.Root.Position + new Vector2(0f, -6f), kind, 6);
            }
        });
    }

    private static ParticleKind ResolveEnchantParticleKind(string enchantmentId)
    {
        if (enchantmentId.Contains(DefIdPatterns.Blaz, StringComparison.OrdinalIgnoreCase)
            || enchantmentId.Contains(DefIdPatterns.Fire, StringComparison.OrdinalIgnoreCase))
            return ParticleKind.Flame;
        if (enchantmentId.Contains(DefIdPatterns.Chill, StringComparison.OrdinalIgnoreCase)
            || enchantmentId.Contains(DefIdPatterns.Frost, StringComparison.OrdinalIgnoreCase))
            return ParticleKind.Snow;
        if (enchantmentId.Contains(DefIdPatterns.Grim, StringComparison.OrdinalIgnoreCase)
            || enchantmentId.Contains(DefIdPatterns.Corrupt, StringComparison.OrdinalIgnoreCase))
            return ParticleKind.Shadow;
        if (enchantmentId.Contains(DefIdPatterns.Elastic, StringComparison.OrdinalIgnoreCase)
            || enchantmentId.Contains(DefIdPatterns.Kinetic, StringComparison.OrdinalIgnoreCase))
            return ParticleKind.Blast;
        if (enchantmentId.Contains(DefIdPatterns.Vampiric, StringComparison.OrdinalIgnoreCase))
            return ParticleKind.Blood;
        return ParticleKind.Spark;
    }

    private static Color HtmlOrDefault(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return new Color(hex); }
        catch { return fallback; }
    }

    public void EmitUseItemEffect(ItemInstance item)
    {
        if (_session == null) return;
        Vector2 heroCenter = GridToWorldCenter(_session.Hero.Position);
        string cat = item.Def.Category;
        if (cat == ItemCategories.Scroll)
        {
            PlayHeroAnim(SpriteKeys.Read);
            _particles.EmitSpeck(heroCenter + new Vector2(0f, -8f), SpeckType.Discover, 3);
        }
        else if (cat == ItemCategories.Potion)
        {
            PlayHeroAnim(SpriteKeys.Operate);
            _particles.EmitParticle(heroCenter + new Vector2(0f, -6f), ParticleKind.Energy, 6);
        }
        else if (cat == ItemCategories.Missile)
        {
            PlayHeroAnim(SpriteKeys.Zap);
        }
        else
        {
            PlayHeroAnim(SpriteKeys.Operate);
        }
    }

    private static void UpdateMobHealthBar(ActorVisual vis)
    {
        if (vis.HealthBarBg == null || vis.HealthBarFill == null || vis.Actor is not Mob mob) return;

        bool show = !vis.IsDying && mob.IsAlive && vis.Root.Visible && mob.Hp < mob.MaxHp;
        vis.HealthBarBg.Visible = show;
        if (!show) return;

        float ratio = Math.Clamp(mob.Hp / MathF.Max(1f, mob.MaxHp), 0f, 1f);
        float fillW = mob.Hp > 0 ? Math.Clamp(MathF.Ceiling(ratio * vis.HealthBarWidth), 1f, vis.HealthBarWidth) : 0f;
        vis.HealthBarFill.Size = new Vector2(fillW, 1f);
    }

    /// <summary>英雄的每档护甲占用整行，按图集声明的完整列数跳过前面的护甲行。</summary>
    /// <param name="vis">当前角色的渲染数据。</param>
    /// <returns>相对首行的帧偏移。</returns>
    private static int ResolveHeroArmorFrameOffset(ActorVisual vis) =>
        vis.Actor is Hero hero && vis.Sheet.FrameColumns is int columns ? hero.ArmorTier * columns : 0;

    private static bool visOrChargeAnimExists(ActorVisual vis) =>
        vis.Sheet.Animations.ContainsKey(SpriteKeys.PumpAttack);

    private static void ApplyTransform(Node2D anchorRoot, Sprite2D sprite, GridPoint cell, SpriteSheetDef sheet, float ySortBiasPx)
    {
        var tf = SpriteTransformMath.Compute(sheet, sheet.FrameWidth, sheet.FrameHeight, TileSizePx);
        anchorRoot.Position = new Vector2(
            (float)((cell.X + sheet.Pivot[0]) * TileSizePx),
            (float)((cell.Y + sheet.Pivot[1]) * TileSizePx) + ySortBiasPx);
        sprite.Position = new Vector2((float)tf.OriginOffsetPxX, (float)tf.OriginOffsetPxY);
        sprite.Scale = new Vector2((float)tf.ScaleX, (float)tf.ScaleY);
    }

    private static Vector2 AnchorForActor(GridPoint cell, SpriteSheetDef sheet) =>
        new((float)((cell.X + sheet.Pivot[0]) * TileSizePx),
            (float)((cell.Y + sheet.Pivot[1]) * TileSizePx) + 0.1f);

    private void SetActorAnim(string actorId, string animName)
    {
        if (!_actorNodes.TryGetValue(actorId, out var vis)) return;
        if (!vis.Sheet.Animations.ContainsKey(animName))
            animName = SpriteKeys.Idle;
        if (animName == SpriteKeys.Run && vis.Anim == SpriteKeys.Run)
            return;
        vis.Anim = animName;
        vis.AnimTimer = 0f;
        // 仅提供命名待机帧的怪物没有动画可逐帧更新，动作结束时主动还原。
        if (vis.Actor is Mob && animName == SpriteKeys.Idle
            && (!vis.Sheet.Animations.TryGetValue(animName, out var idle) || idle.Frames.Count == 0))
            vis.Sprite.Texture = _app.MobSprites.Frame(vis.Sheet);
    }

    private float GetAnimDuration(string actorId, string animName)
    {
        if (!_actorNodes.TryGetValue(actorId, out var vis)) return 0f;
        if (!vis.Sheet.Animations.TryGetValue(animName, out var anim) || anim.Frames.Count == 0)
            return 0f;
        return anim.Frames.Count / MathF.Max(1f, (float)anim.Fps);
    }

    /// <summary>
    /// 英雄行动结束后如仍有飞行弹道未抵达，先推迟地面物品掉落、开门与目标死亡动画到命中时刻再同步，
    /// 并立即清除本回合飞行延迟防止后续怪物行动误继承。
    /// </summary>
    private void OnTurnAdvanced()
    {
        if (_sequenceQueue.CurrentFlightDelay > 0.005f)
        {
            _deferSyncUntilImpact = true;
            float delay = _sequenceQueue.CurrentFlightDelay;
            _sequenceQueue.EndTurnCapture();
            _sequenceQueue.ScheduleImpact(delay, () =>
            {
                _deferSyncUntilImpact = false;
                RefreshDynamicState();
            });
            return;
        }
        RefreshDynamicState();
    }

    private void FlashActor(string actorId, Color flashColor)
    {
        if (!_actorNodes.TryGetValue(actorId, out var vis) || vis.IsDying) return;
        vis.Sprite.SelfModulate = flashColor;
        var tween = CreateTween();
        tween.TweenProperty(vis.Sprite, "self_modulate", Colors.White, 0.18);
    }

    private void SpawnFloatingText(
        string actorId,
        string text,
        Color color,
        FloatingTextIcon icon = FloatingTextIcon.None,
        bool iconLeft = true,
        bool shouldScale = false)
    {
        if (!_actorNodes.TryGetValue(actorId, out var vis) || !vis.Root.Visible) return;
        FloatingTextRequested?.Invoke(new FloatingTextRequest(
            actorId,
            vis.Root.Position + new Vector2(0f, -14f),
            text,
            color,
            icon,
            iconLeft,
            shouldScale));
    }

    private void UpdateChargeWarning(BossChargeEvent e)
    {
        ClearChargeOverlays();
        if (_session == null) return;
        for (int dy = -e.Radius; dy <= e.Radius; dy++)
            for (int dx = -e.Radius; dx <= e.Radius; dx++)
            {
                var p = new GridPoint(e.Center.X + dx, e.Center.Y + dy);
                if (!_session.Map.Contains(p) || !_session.Map.IsPassable(p)) continue;
                var rect = new ColorRect
                {
                    Position = new Vector2(p.X * TileSizePx, p.Y * TileSizePx),
                    Size = new Vector2(TileSizePx, TileSizePx),
                    Color = new Color(1f, 0.15f, 0.15f, 0.25f),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                _fxLayer.AddChild(rect);
                _chargeOverlays[p] = rect;
            }
    }

    private void ClearChargeOverlays()
    {
        foreach (var rect in _chargeOverlays.Values) rect.QueueFree();
        _chargeOverlays.Clear();
    }

    private static bool IsWall(LevelMap map, int x, int y)
    {
        var p = new GridPoint(x, y);
        return !map.Contains(p) || map.GroundAt(p) == TerrainType.Wall;
    }

    private static FacilityInstance? GetDoorAt(LevelMap map, int x, int y)
    {
        var p = new GridPoint(x, y);
        if (!map.Contains(p) || !map.TryGetFacilityAt(p, out var f)) return null;
        return f.IsDoor ? f : null;
    }

    private static bool IsSidewaysDoorCell(LevelMap map, GridPoint p) =>
        map.TryGetFacilityAt(p, out var facility) && facility.IsSidewaysDoor;

    private void ClearLayers()
    {
        foreach (Node child in _groundLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _itemLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _ySortLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _upperWallLayer.GetChildren()) child.QueueFree();
        ClearChargeOverlays();
        _deferSyncUntilImpact = false;
        _openingChest = null;
        _sequenceQueue.Clear();
        _blobRenderer.Reset();
        _particles.Clear();
        _drawnTerrain = [];
        _dirtyTiles.Clear();
        HighlightGates([]);
        _wallTorches.Clear();
        _cellVisuals.Clear();
        _facilityNodes.Clear();
        _trapNodes.Clear();
        _disguises.Clear();
        _exitSprite = null;
        _itemNodes.Clear();
        _actorNodes.Clear();
    }
}

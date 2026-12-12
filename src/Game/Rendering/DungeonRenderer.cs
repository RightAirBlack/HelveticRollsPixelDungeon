using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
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
    private ShaderMaterial? _waterMaterial;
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

    // 每个逻辑格对应的所有地形视觉子节点（含分配到墙格的 wall_overhang，实现探索/视野同步着色）。
    private readonly Dictionary<GridPoint, List<CanvasItem>> _cellVisuals = [];

    private readonly Dictionary<string, FacilityVisual> _facilityNodes = [];
    private readonly Dictionary<string, (Node2D Root, Sprite2D Sprite, ItemVisualEffects.ItemGlowSpec? Glow)> _itemNodes = [];
    private readonly Dictionary<string, ActorVisual> _actorNodes = [];
    private readonly Dictionary<GridPoint, ColorRect> _chargeOverlays = [];
    private readonly List<IDisposable> _subscriptions = [];

    private float _pulseTime;
    private float _itemSparkleTimer;
    private float _chargeParticleTimer;
    private bool _isHeroSleeping;
    private Sprite2D _sleepIcon = null!;
    private bool _sleepIconGrowing;
    private int _lastHeroStrength = -1;

    private readonly VisualSequenceQueue _sequenceQueue = new();
    private readonly VanillaFxFactory _vanillaFx = new();
    private readonly BlobRenderer _blobRenderer = new();
    private bool _deferSyncUntilImpact;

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
        public bool IsDying { get; set; }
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
        AddChild(_fogSprite);
        AddChild(_fxLayer);
        _fxLayer.AddChild(_particles);
        _sleepIcon = new Sprite2D
        {
            Texture = _app.Textures.LoadTexture("res://assets/interfaces/icons.png"),
            RegionEnabled = true, RegionRect = new Rect2(16, 80, 9, 8),
            TextureFilter = TextureFilterEnum.Nearest, Visible = false
        };
        _fxLayer.AddChild(_sleepIcon);

        _shadowTexture = _app.Textures.LoadTexture("res://assets/interfaces/shadow.png");

        var waterShader = new Shader
        {
            Code = """
                   shader_type canvas_item;
                   uniform vec2 tile_offset = vec2(0.0, 0.0);
                   void fragment() {
                       // 对 32x32 完整水纹纹理采样四分之一格并做平滑平铺卷动，绝不触及 Region 边界造成白条闪烁。
                       vec2 uv = fract(UV * 0.5 + tile_offset + vec2(TIME * 0.045, TIME * 0.025));
                       COLOR = texture(TEXTURE, uv);
                   }
                   """
        };
        _waterMaterial = new ShaderMaterial { Shader = waterShader };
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

        _subscriptions.Add(session.Events.Subscribe<FloorChangedEvent>(_ => RebuildFloor()));
        _subscriptions.Add(session.Events.Subscribe<TurnAdvancedEvent>(_ => OnTurnAdvanced()));
        _subscriptions.Add(session.Events.Subscribe<EntityMovedEvent>(OnEntityMoved));
        _subscriptions.Add(session.Events.Subscribe<SearchPerformedEvent>(OnSearchPerformed));
        _subscriptions.Add(session.Events.Subscribe<CombatEvent>(OnCombat));
        _subscriptions.Add(session.Events.Subscribe<HealthChangedEvent>(OnHealthChanged));
        _subscriptions.Add(session.Events.Subscribe<ProjectileFiredEvent>(OnProjectileFired));
        _subscriptions.Add(session.Events.Subscribe<EnchantmentTriggeredEvent>(OnEnchantmentTriggered));
        _subscriptions.Add(session.Events.Subscribe<ItemVisualActionEvent>(OnItemVisualAction));
        _subscriptions.Add(session.Events.Subscribe<BeamVisualEvent>(OnBeamVisual));
        _subscriptions.Add(session.Events.Subscribe<LightningArcsEvent>(OnLightningArcs));
        _subscriptions.Add(session.Events.Subscribe<ConeVisualEvent>(OnConeVisual));
        _subscriptions.Add(session.Events.Subscribe<ExplosionVisualEvent>(OnExplosionVisual));
        _subscriptions.Add(session.Events.Subscribe<ChainsVisualEvent>(OnChainsVisual));
        _subscriptions.Add(session.Events.Subscribe<SplashVisualEvent>(OnSplashVisual));
        _subscriptions.Add(session.Events.Subscribe<ScreenFlashEvent>(OnScreenFlash));
        _subscriptions.Add(session.Events.Subscribe<SpellSpriteEvent>(OnSpellSprite));
        _subscriptions.Add(session.Events.Subscribe<FlareVisualEvent>(OnFlareVisual));
        _subscriptions.Add(session.Events.Subscribe<LevelUpEvent>(e =>
        {
            SpawnFloatingText(
                e.HeroId,
                _app.Text("ui.combat.level_up", new Dictionary<string, object?> { ["level"] = e.Level }),
                new Color(1f, 0.88f, 0.3f),
                FloatingTextIcon.Experience,
                shouldScale: true);
            if (_actorNodes.TryGetValue(e.HeroId, out var vis))
                _particles.EmitSpeck(vis.Root.Position + new Vector2(0f, -8f), SpeckType.Star, 12);
        }));
        _subscriptions.Add(session.Events.Subscribe<MobNoticedEnemyEvent>(e =>
        {
            if (session.Hero.FieldOfView.Contains(e.Position))
                SpawnFloatingText(e.MobId, "!", Colors.Yellow);
        }));
        _subscriptions.Add(session.Events.Subscribe<BossChargeEvent>(UpdateChargeWarning));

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
        float dt = (float)delta;
        _pulseTime += dt;
        bool wasHeroAnimating = _sequenceQueue.IsHeroAnimating;
        _sequenceQueue.Tick(delta);
        if (wasHeroAnimating && !_sequenceQueue.IsHeroAnimating)
        {
            HeroAnimationFinished?.Invoke();
            if (_session != null && _actorNodes.TryGetValue(_session.Hero.Id, out var heroRunVis)
                && heroRunVis.Anim == SpriteKeys.Run
                && (heroRunVis.MoveTween is not { } heroMove || !heroMove.IsRunning()))
            {
                SetActorAnim(_session.Hero.Id, SpriteKeys.Idle);
            }
        }
        _blobRenderer.Tick(delta, _session, _particles, GridToWorldCenter);

        // 驱动所有角色帧动画与平滑移动/死亡过渡（支持 attack/zap/operate/read/pumpAttack 单次后回 idle）。
        foreach (var (id, vis) in _actorNodes)
        {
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

            if (vis.Anim == SpriteKeys.Die && idx >= anim.Frames.Count)
            {
                // 死亡动画定格在最后一帧，交由淡出补间移除节点。
                int lastFrame = anim.Frames[^1] + ResolveHeroArmorFrameOffset(vis);
                if (_app.Textures.GetFrame(vis.Sheet, lastFrame) is { } endTex)
                    vis.Sprite.Texture = endTex;
                continue;
            }

            int frame = anim.Frames[idx % anim.Frames.Count] + ResolveHeroArmorFrameOffset(vis);
            if (_app.Textures.GetFrame(vis.Sheet, frame) is { } tex)
                vis.Sprite.Texture = tex;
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

        // 地面带特效物品周期性冒出微粒闪烁。
        _itemSparkleTimer -= dt;
        if (_itemSparkleTimer <= 0f)
        {
            _itemSparkleTimer = 0.35f;
            if (_session != null)
            {
                foreach (var entry in _itemNodes.Values)
                {
                    if (!entry.Root.Visible || entry.Glow is not { SparkleKind: { } kind }) continue;
                    var cell = WorldToGrid(entry.Root.Position);
                    if (!_session.Hero.FieldOfView.Contains(cell)) continue;
                    if (Random.Shared.NextDouble() < 0.45)
                        _particles.EmitParticle(entry.Root.Position + new Vector2(0f, -2f), kind, 1);
                }
            }
        }

        if (_isHeroSleeping && _session?.Hero.IsAlive == true && _actorNodes.TryGetValue(_session.Hero.Id, out var heroVis))
        {
            float scale = Math.Clamp(_sleepIcon.Scale.X + (_sleepIconGrowing ? dt : -dt) * 0.5f, 1f, 1.2f);
            if (scale >= 1.2f) _sleepIconGrowing = false;
            if (scale <= 1f) _sleepIconGrowing = true;
            _sleepIcon.Scale = Vector2.One * scale;
            var rect = heroVis.Sprite.GetRect();
            _sleepIcon.GlobalPosition = heroVis.Sprite.ToGlobal(new Vector2(rect.End.X, rect.Position.Y)) - new Vector2(0, 4);
            _sleepIcon.Visible = true;
        }
        else
            _sleepIcon.Visible = false;
    }

    public void RebuildFloor()
    {
        if (_session == null) return;
        _waterTexture = null;
        string terrainId = _session.Region.TerrainThemeId ?? BaseVisualIds.SewersTerrain;
        _terrainSheet = _app.Data.Database.Sprites[terrainId];
        if (_session.Region.Extra.TryGetValue(RegionKeys.WaterTexture, out var waterPathEl)
            && waterPathEl.GetString() is { } waterPath)
        {
            _waterTexture = _app.Textures.LoadTexture(waterPath);
        }

        ClearLayers();
        var map = _session.Map;
        _loadedDepth = map.Depth;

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
        if (_deferSyncUntilImpact) return;

        // 1. 地形与静态贴图保持原色可见，完全由 2×2 线性过滤的战争迷雾层完成柔边过渡、压暗与墙外遮黑。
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
        if (terrain == TerrainType.Water)
        {
            if (_waterTexture != null && _waterMaterial != null)
            {
                var cellMat = (ShaderMaterial)_waterMaterial.Duplicate();
                cellMat.SetShaderParameter("tile_offset", new Vector2((p.X & 1) * 0.5f, (p.Y & 1) * 0.5f));
                float scaleX = TileSizePx / MathF.Max(1f, _waterTexture.GetWidth());
                float scaleY = TileSizePx / MathF.Max(1f, _waterTexture.GetHeight());
                var waterRect = new Sprite2D
                {
                    Texture = _waterTexture,
                    Material = cellMat,
                    Centered = false,
                    Position = worldOrigin,
                    Scale = new Vector2(scaleX, scaleY),
                    TextureFilter = TextureFilterEnum.Nearest
                };
                _groundLayer.AddChild(waterRect);
                bucket.Add(waterRect);
            }
            int waterMask =
                (map.Contains(new(p.X, p.Y - 1)) && map.GroundAt(new(p.X, p.Y - 1)) != TerrainType.Water ? 1 : 0) +
                (map.Contains(new(p.X + 1, p.Y)) && map.GroundAt(new(p.X + 1, p.Y)) != TerrainType.Water ? 2 : 0) +
                (map.Contains(new(p.X, p.Y + 1)) && map.GroundAt(new(p.X, p.Y + 1)) != TerrainType.Water ? 4 : 0) +
                (map.Contains(new(p.X - 1, p.Y)) && map.GroundAt(new(p.X - 1, p.Y)) != TerrainType.Water ? 8 : 0);
            AddStaticTile(_groundLayer, _terrainSheet, $"{SpriteKeys.WaterMaskPrefix}{waterMask}", worldOrigin, bucket);
        }
        else if (terrain == TerrainType.Chasm)
        {
            string chasmFrame = SpriteKeys.Chasm;
            if (p.Y > 0)
            {
                var north = new GridPoint(p.X, p.Y - 1);
                var northTerrain = map.GroundAt(north);
                if (northTerrain == TerrainType.Wall) chasmFrame = SpriteKeys.ChasmWall;
                else if (northTerrain == TerrainType.Water) chasmFrame = SpriteKeys.ChasmWater;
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
            bool isBossExitFloor = _session != null && map.Depth >= _session.Region.MaxDepth;
            string groundFrame = terrain switch
            {
                TerrainType.Grass => ((p.X + p.Y) & 1) == 0 ? SpriteKeys.Grass : SpriteKeys.GrassAlt,
                TerrainType.Entrance => SpriteKeys.Entrance,
                TerrainType.Exit => map.IsExitLocked ? SpriteKeys.LockedExit
                    : isBossExitFloor ? SpriteKeys.UnlockedExit : SpriteKeys.Exit,
                TerrainType.Pedestal => SpriteKeys.Pedestal,
                _ => ((p.X * 7 + p.Y * 13) & 3) == 0 ? SpriteKeys.FloorAlt1
                    : ((p.X * 11 + p.Y * 5) & 7) == 0 ? SpriteKeys.FloorDeco
                    : SpriteKeys.Floor
            };
            AddStaticTile(_groundLayer, _terrainSheet, groundFrame, worldOrigin, bucket);
        }

        // --- 关键修复：若南邻 (x, y+1) 在地图内且是墙，在本格的 UpperWallLayer 绘制墙顶北侧透视遮檐 wall_overhang；
        //     若本格自身是横向夹墙门，则改画 4 向侧门门框下半截 door_sideways_frame_{mask}（开门与关门全程常驻）。 ---
        var southPos = new GridPoint(p.X, p.Y + 1);
        if (map.Contains(southPos) && map.GroundAt(southPos) == TerrainType.Wall)
        {
            int overhangMask =
                (!IsWall(map, p.X + 1, p.Y + 1) ? 1 : 0) +
                (!IsWall(map, p.X - 1, p.Y + 1) ? 2 : 0);
            string overhangFrame = IsSidewaysDoorCell(map, p)
                ? $"{SpriteKeys.DoorSidewaysFramePrefix}{overhangMask}"
                : $"{SpriteKeys.WallOverhangPrefix}{overhangMask}";
            // 注册到南邻墙 southPos 的桶里，让门框/遮檐严格跟随那堵墙的探索与亮暗状态！
            AddStaticTile(_upperWallLayer, _terrainSheet, overhangFrame, worldOrigin, GetCellBucket(southPos));
        }

        // 仅当 Boss 墙门出口位于本格以北时，在本格绘制 exit_underhang 下沿过渡，普通楼梯不再错叠。
        if (p.Y > 0 && _session != null)
        {
            var north = new GridPoint(p.X, p.Y - 1);
            if (map.GroundAt(north) == TerrainType.Exit && (map.IsExitLocked || map.Depth >= _session.Region.MaxDepth))
                AddStaticTile(_upperWallLayer, _terrainSheet, SpriteKeys.ExitUnderhang, worldOrigin, GetCellBucket(north));
        }

        // 可见陷阱标识
        if (terrain == TerrainType.TrapVisible && _app.Textures.LoadTexture("res://assets/environment/common/terrain_features.png") is { } featTex)
        {
            var trapSprite = new Sprite2D
            {
                Texture = featTex,
                Centered = false,
                RegionEnabled = true,
                RegionRect = new Rect2(0, 0, TileSizePx, TileSizePx),
                Position = worldOrigin,
                TextureFilter = TextureFilterEnum.Nearest
            };
            _groundLayer.AddChild(trapSprite);
            bucket.Add(trapSprite);
        }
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
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                var p = new GridPoint(x, y);
                if (!map.TryGetFacilityAt(p, out var f)) continue;
                seen.Add(f.Id);

                if (!_facilityNodes.TryGetValue(f.Id, out var node))
                {
                    var lowerRoot = new Node2D { Name = $"FacilityLower_{f.Id}" };
                    var lowerSprite = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
                    lowerRoot.AddChild(lowerSprite);
                    _groundLayer.AddChild(lowerRoot);

                    var upperRoot = new Node2D { Name = $"FacilityUpper_{f.Id}" };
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

                bool isSidewaysDoor = IsSidewaysDoorCell(map, p);
                bool isOpenDoor = isSidewaysDoor && map[p] == TerrainType.OpenDoor;

                // 横向夹墙门：开启时隐藏纯门板（仅留门垫与门框），关闭/上锁/水晶时显示解耦后的 16×32 纯侧门门板；可见度由顶层迷雾遮罩统一处理。
                node.LowerRoot.Visible = !isOpenDoor;
                node.LowerSprite.Modulate = Colors.White;
                node.UpperSprite.Modulate = Colors.White;

                if (!isOpenDoor)
                {
                    string spriteId = isSidewaysDoor ? ResolveSidewaysDoorSpriteId(f.ActiveSpriteId) : f.ActiveSpriteId;
                    if (_app.Data.Database.Sprites.TryGet(spriteId, out var sheet)
                        && _app.Textures.GetNamedFrame(sheet, f.ActiveFrame) is { } frameTex)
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
                            node.LowerSprite.Texture = frameTex;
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
                var root = new Node2D { Name = $"Item_{gi.ItemInstanceId}" };
                var sprite = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
                root.AddChild(sprite);
                _itemLayer.AddChild(root);
                _itemLayer.MoveChild(root, 0);
                node = (root, sprite, null);
            }

            bool explored = map.Explored[map.Index(gi.Position)];
            node.Root.Visible = explored;
            node.Sprite.Modulate = inst.FuseRemaining > 0
                ? new Color(1.35f, 0.52f, 0.42f, 1f)
                : Colors.White;

            var glowSpec = ItemVisualEffects.Resolve(inst);
            node.Sprite.Material = glowSpec is { } spec ? ItemVisualEffects.GetGlowMaterial(spec) : null;
            node.Glow = glowSpec;
            _itemNodes[gi.ItemInstanceId] = node;

            var rawTexture = ItemDisplayHelper.ResolveItemIcon(_app, inst);
            var texture = (Texture2D?)PixelUiFactory.GetTrimmedTexture(rawTexture) ?? rawTexture;
            node.Sprite.Texture = texture;
            if (texture == null) continue;

            float scale = Math.Min(1f, TileSizePx / (float)Math.Max(texture.GetWidth(), texture.GetHeight()));
            float width = texture.GetWidth() * scale;
            float height = texture.GetHeight() * scale;
            float raise = TileSizePx * (5f / 16f) + Math.Max(0f, TileSizePx / 2f - height);
            node.Root.Position = GridToWorldCenter(gi.Position);
            node.Sprite.Scale = Vector2.One * scale;
            node.Sprite.Position = new Vector2(MathF.Round(-width / 2f), MathF.Round(TileSizePx / 2f - height - raise));
        }

        foreach (string stale in _itemNodes.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            _itemNodes[stale].Root.Hide();
            _itemNodes[stale].Root.QueueFree();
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
            sprite.Texture = _app.Textures.GetNamedFrame(sheet, SpriteKeys.Idle);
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

        // 当位移补间不在运行且逻辑坐标已发生差异（例如刚读档/切层瞬移）时直接对齐。
        if (vis.MoveTween is not { } mt || !mt.IsRunning())
        {
            vis.LogicalCell = actor.Position;
            vis.Root.Position = AnchorForActor(actor.Position, vis.Sheet);
        }

        if (actor is Mob mob)
        {
            if (mob.IsCharging) SetActorAnim(actor.Id, SpriteKeys.Pump);
            else if (vis.Anim == SpriteKeys.Pump) SetActorAnim(actor.Id, SpriteKeys.Idle);
            UpdateMobHealthBar(vis);
        }
    }

    private void OnEntityMoved(EntityMovedEvent e)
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

        if (_session != null && _session.Hero.FieldOfView.Contains(e.To))
        {
            Vector2 center = GridToWorldCenter(e.To);
            var terrain = _session.Map.GroundAt(e.To);
            if (terrain == TerrainType.Water)
            {
                _particles.EmitRipple(GridToWorldCenter(e.To));
                _particles.EmitParticle(center, ParticleKind.Flow, 2);
            }
            else if (terrain == TerrainType.Grass)
            {
                _particles.EmitParticle(center, ParticleKind.Leaf, 4);
            }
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

        _particles.EmitParticle(vis.Root.Position + new Vector2(0f, -8f), ParticleKind.Spark, 8);
        SpawnFloatingText(
            targetId,
            "",
            new Color(1f, 0.92f, 0.18f),
            FloatingTextIcon.Exclamation,
            shouldScale: true);
    }

    private void OnHealthChanged(HealthChangedEvent e)
    {
        if (e.Delta < 0)
        {
            float delay = _sequenceQueue.CurrentFlightDelay;
            _sequenceQueue.ScheduleImpact(delay, () =>
            {
                FlashActor(e.ActorId, new Color(1.4f, 0.35f, 0.35f));
                SpawnFloatingText(
                    e.ActorId,
                    Math.Abs(e.Delta).ToString(),
                    new Color(1f, 0.35f, 0.35f),
                    ResolveDamageIcon(e.Cause));
                if (_actorNodes.TryGetValue(e.ActorId, out var vis) && vis.Root.Visible)
                    _particles.EmitParticle(vis.Root.Position + new Vector2(0f, -6f), ParticleKind.Blood, 6);
                if (_actorNodes.TryGetValue(e.ActorId, out var targetVis))
                    UpdateMobHealthBar(targetVis);
            });
            return;
        }
        else if (e.Delta > 0)
        {
            SpawnFloatingText(
                e.ActorId,
                e.Delta.ToString(),
                new Color(0.45f, 1f, 0.55f),
                FloatingTextIcon.Healing);
            if (_actorNodes.TryGetValue(e.ActorId, out var vis) && vis.Root.Visible)
                _particles.EmitSpeck(vis.Root.Position + new Vector2(0f, -8f), SpeckType.Healing, 3);
        }

        if (_actorNodes.TryGetValue(e.ActorId, out var tv))
            UpdateMobHealthBar(tv);
    }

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

    public void PlayHeroAnim(string animName)
    {
        if (_session != null)
            SetActorAnim(_session.Hero.Id, animName);
    }

    public void SetSleeping(bool sleeping)
    {
        _isHeroSleeping = sleeping;
        if (sleeping)
        {
            _sleepIconGrowing = true;
            _sleepIcon.Scale = Vector2.One * (1f + Random.Shared.NextSingle() * 0.2f);
        }
        else
            _sleepIcon.Visible = false;
    }

    public void ShowHeroStatus(string key)
    {
        if (_session != null) SpawnFloatingText(_session.Hero.Id, _app.Text(key), Colors.White);
    }

    private void OnSearchPerformed(SearchPerformedEvent ev)
    {
        // 暗门显形会改变相邻墙面的拼接和遮挡层，须同步重建静态地形。
        if (_session is {} session && ev.DiscoveredCells.Any(p => session.Map[p].IsDoor()))
            RebuildFloor();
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
        foreach (var cell in ev.DiscoveredCells)
            _particles.EmitDiscover(GridToWorldCenter(cell));
    }

    private void OnProjectileFired(ProjectileFiredEvent ev)
    {
        if (_session == null) return;
        float heroCastDur = 0f;
        if (ev.SourceId == _session.Hero.Id && ev.Kind != "throw_return")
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

        if (ev.Kind is "throw" or "throw_return")
        {
            float dur = _vanillaFx.SpawnMissileFlight(_fxLayer, ev.ItemDefId, fromWorld, toWorld);
            if (ev.Kind == "throw")
            {
                _sequenceQueue.BeginFlight(dur);
                if (heroCastDur > 0f)
                    _sequenceQueue.BeginHeroAnimation(MathF.Max(dur, heroCastDur));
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
        if (ev.ActorId == _session.Hero.Id && ev.ActionKind != "shatter")
        {
            string anim = ev.ActionKind switch
            {
                "read" or "magic_mapping" => SpriteKeys.Read,
                "zap" => SpriteKeys.Zap,
                _ => SpriteKeys.Operate
            };
            PlayHeroAnim(anim);
            if (_sequenceQueue.CurrentFlightDelay <= 0.005f)
                _sequenceQueue.BeginHeroAnimation(MathF.Min(GetAnimDuration(_session.Hero.Id, anim), 0.28f));
        }

        switch (ev.ActionKind)
        {
            case "read":
                _particles.EmitSpeck(pos + new Vector2(0f, -8f), SpeckType.Discover, 3);
                break;
            case "identify":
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

    private void OnBeamVisual(BeamVisualEvent ev)
    {
        Color tint = HtmlOrDefault(ev.ColorHex, new Color(1f, 0.96f, 0.65f));
        float dur = _vanillaFx.SpawnBeam(_fxLayer, GridToWorldCenter(ev.From), GridToWorldCenter(ev.To), ev.BeamKind, tint);
        _sequenceQueue.BeginFlight(dur);
    }

    private void OnLightningArcs(LightningArcsEvent ev)
    {
        if (ev.Arcs.Count == 0) return;
        var mapped = ev.Arcs.Select(a => (GridToWorldCenter(a.From), GridToWorldCenter(a.To))).ToArray();
        float dur = _vanillaFx.SpawnLightning(_fxLayer, _particles, mapped);
        _sequenceQueue.BeginFlight(dur);
    }

    private void OnConeVisual(ConeVisualEvent ev)
    {
        var centers = ev.Cells.Select(GridToWorldCenter).ToArray();
        _vanillaFx.SpawnConeFx(_particles, centers, ev.ConeKind);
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
        _vanillaFx.SpawnWorldFlare(_fxLayer, GridToWorldCenter(ev.Center), ev.Rays, ev.Radius, ev.Duration, col);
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

    private static int ResolveHeroArmorFrameOffset(ActorVisual vis) =>
        vis.Actor is Hero hero ? hero.ArmorTier * 21 : 0;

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
        vis.Sprite.Modulate = flashColor;
        var tween = CreateTween();
        tween.TweenProperty(vis.Sprite, "modulate", Colors.White, 0.18);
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
        return IsDoorFacility(f) ? f : null;
    }

    private static bool IsDoorFacility(FacilityInstance f) =>
        f.Def.Tags.Contains(DefTags.Door, StringComparer.OrdinalIgnoreCase)
        || f.Def.Id.Contains(DefIdPatterns.Door, StringComparison.OrdinalIgnoreCase);

    private static bool IsSidewaysDoorCell(LevelMap map, GridPoint p) =>
        GetDoorAt(map, p.X, p.Y) is { } door && (door.State.StartsWith(FacilityStates.SidewaysPrefix, StringComparison.Ordinal)
            || IsWall(map, p.X, p.Y - 1) && IsWall(map, p.X, p.Y + 1));

    private static string ResolveSidewaysDoorSpriteId(string normalSpriteId) =>
        !normalSpriteId.Contains(DefIdPatterns.SidewaysDoorSegment, StringComparison.OrdinalIgnoreCase) && normalSpriteId.Contains(DefIdPatterns.DoorSegment, StringComparison.OrdinalIgnoreCase)
            ? normalSpriteId.Replace(DefIdPatterns.DoorSegment, DefIdPatterns.SidewaysDoorSegment, StringComparison.OrdinalIgnoreCase)
            : normalSpriteId;

    private void ClearLayers()
    {
        foreach (Node child in _groundLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _itemLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _ySortLayer.GetChildren()) child.QueueFree();
        foreach (Node child in _upperWallLayer.GetChildren()) child.QueueFree();
        ClearChargeOverlays();
        _deferSyncUntilImpact = false;
        _sequenceQueue.Clear();
        _blobRenderer.Reset();
        _particles.Clear();
        _cellVisuals.Clear();
        _facilityNodes.Clear();
        _itemNodes.Clear();
        _actorNodes.Clear();
    }
}

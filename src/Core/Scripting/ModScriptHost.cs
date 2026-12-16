using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Mods;
using Jint;

namespace HelveticRolls.Core.Scripting;

// 每个宿主绑定一个会话。按 ModLoader 已确定的拓扑顺序安装行为与钩子，
// 引擎在同一 Mod 的文件间复用，JS 对象和函数始终留在创建它们的引擎中。
public sealed class ModScriptHost(LoadedGameData data, ScriptSandboxOptions? sandbox = null) : IScriptHookDispatcher
{
    internal ScriptSandboxOptions Options { get; } = sandbox ?? new();
    internal int CallbackDepth { get; set; }
    private readonly List<ScriptDiagnostic> _diagnostics = [];
    public IReadOnlyList<ScriptDiagnostic> Diagnostics => _diagnostics.AsReadOnly();
    private readonly Dictionary<string, List<ScriptCallback>> _hooks = [];
    private readonly Dictionary<string, ScriptCallback> _painters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missingPainters = new(StringComparer.Ordinal);
    internal bool DrawingRoom { get; private set; }
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<ModScriptContext> _contexts = [];
    private GameSession? _session;
    private bool _disposed;

    internal void Attach(GameSession session)
    {
        if (_session != null || _disposed) throw new InvalidOperationException("The script host is already bound or disposed.");
        _session = session;
        var packages = data.ScriptFiles.ToLookup(f => f.ModId, StringComparer.Ordinal);
        foreach (var mod in data.LoadedMods)
        {
            var files = packages[mod.Id];
            if (!files.Any()) continue;
            var ctx = new ModScriptContext(this, mod.Id);
            _contexts.Add(ctx);
            try { ctx.Install(session); }
            catch (Exception ex) when (ex is JintException or TimeoutException)
            {
                Report(mod.Id, files.First().Path, "init", ex);
                if (Options.StrictThrowOnError) throw;
                continue;
            }
            foreach (var file in files) ctx.Load(file);
        }
        if (_diagnostics.Any(d => d.Operation is "load" or "init"))
        {
            // 文件失败后，引用该文件行为的 JSON 仍在数据库中。保留已注册的旧实现，
            // 仅为缺失契约安装无副作用的占位；不可用物品无法使用，也不会被消耗。
            var disabled = new UnavailableBehavior();
            FillMissing<IItemUseBehavior>(data.Database.Items.SelectMany(d => d.Behaviors), disabled);
            FillMissing<IMobBehavior>(data.Database.Mobs.SelectMany(d => d.Behaviors), disabled);
            FillMissing<IBuffBehavior>(data.Database.Buffs.SelectMany(d => d.Behaviors), disabled);
            FillMissing<IFacilityBehavior>(data.Database.Facilities.SelectMany(d => d.Behaviors), disabled);
        }

        void FillMissing<T>(IEnumerable<BehaviorBinding> bindings, T fallback) where T : class
        {
            foreach (string id in bindings.Select(b => b.BehaviorId).Distinct(StringComparer.Ordinal))
            {
                try { session.Behaviors.Resolve<T>(id); }
                catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException)
                {
                    session.Behaviors.RegisterOrReplace(id, fallback);
                }
            }
        }

        foreach (var room in data.Database.Rooms)
        {
            if (room.ScriptId is not {} scriptId || _painters.ContainsKey(scriptId)) continue;
            _missingPainters.Add(scriptId);
            Report(data.Database.Rooms.SourceModId(room.Id), room.Id, "load",
                new InvalidDataException($"Missing room painter {scriptId}."), scriptId);
            if (Options.StrictThrowOnError) throw new InvalidDataException($"Missing room painter {scriptId}.");
        }
    }

    internal void Detach(GameSession session)
    {
        if (_session != session) return;
        foreach (var sub in _subscriptions) sub.Dispose();
        foreach (var ctx in _contexts) ctx.Dispose();
        _subscriptions.Clear();
        _contexts.Clear();
        _hooks.Clear();
        _painters.Clear();
        _missingPainters.Clear();
        _session = null;
        _disposed = true;
    }

    internal Action PrepareRegistration(string kind, string id, ScriptCallback callback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var session = _session!;
        var registry = session.Behaviors;
        switch (kind)
        {
            case "item": return () => registry.RegisterOrReplace<IItemUseBehavior>(id, new JsItemUseBehavior(callback));
            case "mob": return () => registry.RegisterOrReplace<IMobBehavior>(id, new JsMobBehavior(callback));
            case "buff": return () => registry.RegisterOrReplace<IBuffBehavior>(id, new JsBuffBehavior(callback));
            case "facility": return () => registry.RegisterOrReplace<IFacilityBehavior>(id, new JsFacilityBehavior(callback));
            case "room": return () => _painters[id] = callback;
            case "event":
                var subscribe = ScriptEvents.Prepare(id, session.Events, session.ScriptEntities, dto => callback.Invoke("event", dto));
                return () => _subscriptions.Add(subscribe());
            case "hook":
                return () =>
                {
                    if (!_hooks.TryGetValue(id, out var handlers)) _hooks.Add(id, handlers = []);
                    handlers.Add(callback);
                };
            default: throw new ArgumentException("Unknown registration type.");
        }
    }

    /// <summary>房间画笔仅收到序列化快照。回传 JSON 在沙箱调用内构造，解析和引用检查通过后才能落图。</summary>
    /// <param name="def">房间定义。</param>
    /// <param name="context">传给 JS 的只读房间快照。</param>
    /// <returns>解析后的格子与物资提案；缺失画笔或未返回内容时为 null。</returns>
    internal RoomPaintDef? PaintRoom(RoomDef def, RoomPaintDto context)
    {
        if (_missingPainters.Contains(def.ScriptId!)) return null;
        if (!_painters.TryGetValue(def.ScriptId!, out var callback))
            throw new InvalidDataException($"Missing room painter {def.ScriptId}.");
        DrawingRoom = true;
        try
        {
            var value = callback.Invoke("paintRoom", context);
            if (value.IsUndefined()) return null;
            if (!value.IsString() || value.AsString().Length > 65536)
                throw new InvalidDataException($"Invalid room painter output for {def.Id}.");
            return JsonSerializer.Deserialize<RoomPaintDef>(value.AsString(), DefJson.Options)
                ?? throw new InvalidDataException($"Room painter {def.ScriptId} returned null.");
        }
        finally { DrawingRoom = false; }
    }

    internal void ReportRoomError(RoomDef def, Exception error)
    {
        Report(data.Database.Rooms.SourceModId(def.Id), def.Id, "paintRoom", error, def.ScriptId);
        if (Options.StrictThrowOnError) throw new InvalidDataException($"Invalid room {def.Id}.", error);
    }

    internal void Report(string modId, string path, string operation, Exception ex, string? behaviorId = null,
        string? hookName = null)
    {
        _diagnostics.Add(new(modId, path, operation, ex.GetType().Name, ex.Message, behaviorId, hookName));
    }

    public void DispatchBeforeDamage(DamageInterceptDto ctx) => Dispatch("onBeforeDamage", ctx);
    public void DispatchBeforeTurn(TurnInterceptDto ctx) => Dispatch("onBeforeTurn", ctx);
    public void DispatchBeforeItemUse(ItemUseInterceptDto ctx) => Dispatch("onBeforeItemUse", ctx);

    private void Dispatch(string name, InterceptDto ctx)
    {
        if (!_hooks.TryGetValue(name, out var handlers)) return;
        foreach (var callback in handlers)
        {
            // 每个 Mod 看到前者已提交的值。取消立即短路，后续处理器不能撤销取消。
            if (ctx.Cancelled) break;
            var result = callback.Invoke(name, ctx);
            if (result.IsBoolean() && result.AsBoolean()) ctx.Cancelled = true;
            else if (ctx is DamageInterceptDto damage && result.IsNumber()) damage.Damage = (int)result.AsNumber();
        }
    }
}

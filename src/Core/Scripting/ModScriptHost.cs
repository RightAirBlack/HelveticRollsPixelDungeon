using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Mods;
using Jint;

namespace HelveticRolls.Core.Scripting;

/// <summary>
/// 绑定单个 <see cref="GameSession"/> 的 Mod 脚本宿主：
/// 按 Mod 拓扑顺序加载独立 Jint 引擎上下文，在加载提交后统一把 JS 组件与事件订阅接入 <see cref="IComponentRegistry"/> 与 <see cref="IGameplayEventBus"/>。
/// </summary>
public sealed class ModScriptHost(LoadedGameData data, ScriptSandboxOptions? sandbox = null)
{
    internal const int MaxActiveSubscriptionsPerMod = 256;

    internal ScriptSandboxOptions Options { get; } = sandbox ?? new();
    internal int CallbackDepth { get; set; }
    private readonly List<ScriptDiagnostic> _diagnostics = [];
    public IReadOnlyList<ScriptDiagnostic> Diagnostics => _diagnostics.AsReadOnly();
    private readonly Dictionary<string, ScriptCallback> _painters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missingPainters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptCallback> _trapHandlers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missingTrapHandlers = new(StringComparer.Ordinal);
    internal bool DrawingRoom { get; private set; }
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
            var ctx = new ModScriptContext(this, session, mod.Id);
            _contexts.Add(ctx);
            try { ctx.Install(); }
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
            // 文件失败后，引用该文件组件的实体定义仍在数据库中；为缺失的组件注册安全无副作用的占位，防止游玩崩溃。
            var disabled = new UnavailableComponent();
            IEnumerable<EntityDef> allEntities = data.Database.Heroes.Cast<EntityDef>()
                .Concat(data.Database.Mobs)
                .Concat(data.Database.Items)
                .Concat(data.Database.Buffs)
                .Concat(data.Database.Facilities)
                .Concat(data.Database.Enchantments);

            foreach (var entity in allEntities)
            {
                foreach (string id in entity.Components.Keys)
                    FillIfMissing(id, disabled);
                foreach (var group in entity.ComponentGroups.Values)
                    foreach (var (id, val) in group)
                        if (val.ValueKind != JsonValueKind.Null)
                            FillIfMissing(id, disabled);
            }
        }

        void FillIfMissing(string componentId, UnavailableComponent fallback)
        {
            if (!session.Components.TryResolve(componentId, out _))
                session.Components.RegisterOrReplace(componentId, fallback);
        }

        foreach (var room in data.Database.Rooms)
        {
            if (room.ScriptId is not {} scriptId || _painters.ContainsKey(scriptId)) continue;
            _missingPainters.Add(scriptId);
            Report(data.Database.Rooms.SourceModId(room.Id), room.Id, "load",
                new InvalidDataException($"Missing room painter {scriptId}."), scriptId);
            if (Options.StrictThrowOnError) throw new InvalidDataException($"Missing room painter {scriptId}.");
        }

        foreach (var trap in data.Database.Traps)
        {
            if (trap.ScriptId is not {} scriptId || _trapHandlers.ContainsKey(scriptId)) continue;
            _missingTrapHandlers.Add(scriptId);
            Report(data.Database.Traps.SourceModId(trap.Id), trap.Id, "load",
                new InvalidDataException($"Missing trap handler {scriptId}."), scriptId);
            if (Options.StrictThrowOnError) throw new InvalidDataException($"Missing trap handler {scriptId}.");
        }
    }

    internal void Detach(GameSession session)
    {
        if (_session != session) return;
        foreach (var ctx in _contexts) ctx.Dispose();
        _contexts.Clear();
        _painters.Clear();
        _missingPainters.Clear();
        _trapHandlers.Clear();
        _missingTrapHandlers.Clear();
        _session = null;
        _disposed = true;
    }

    internal Action PrepareComponentRegistration(string componentId, string metaJson, ScriptCallback callback)
    {
        if (!ScriptGameApi.IsValidNamespacedId(componentId))
            throw new ArgumentException($"Component ID must be 'namespace:local_name', got '{componentId}'.");

        var meta = JsonSerializer.Deserialize<ComponentRegistrationMeta>(metaJson, DefJson.Options)
            ?? throw new InvalidDataException($"Invalid metadata for component '{componentId}'.");
        HashSet<string> methods = meta.Methods is { Count: > 0 }
            ? new(meta.Methods, StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

        List<ComponentEventSubscription> subscriptions = [];
        if (meta.Events is { Count: > 0 })
        {
            foreach (var ev in meta.Events)
            {
                if (!ScriptGameApi.IsValidNamespacedId(ev.EventId))
                    throw new ArgumentException($"Subscribed event ID must be 'namespace:local_name', got '{ev.EventId}'.");
                string phase = string.IsNullOrWhiteSpace(ev.Phase) ? EventPhases.After : ev.Phase;
                if (phase is not (EventPhases.Before or EventPhases.After))
                    throw new ArgumentException($"Invalid event phase '{phase}' on component '{componentId}'.");
                string role = string.IsNullOrWhiteSpace(ev.Role) ? EventRoles.Any : ev.Role;
                int priority = ev.Priority ?? EventPriority.Normal;
                subscriptions.Add(new(ev.EventId, phase, role, priority));
            }
        }

        var session = _session!;
        return () => session.Components.RegisterOrReplace(
            componentId,
            new JsComponentAdapter(callback, subscriptions.AsReadOnly(), methods));
    }

    internal Action PreparePainterRegistration(string roomScriptId, ScriptCallback callback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomScriptId);
        return () => _painters[roomScriptId] = callback;
    }

    internal Action PrepareTrapHandlerRegistration(string trapScriptId, ScriptCallback callback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trapScriptId);
        return () => _trapHandlers[trapScriptId] = callback;
    }

    /// <summary>调用 Mod 注册的陷阱触发脚本，仅传递只读 DTO 上下文并在沙箱内限制异常传播。</summary>
    /// <param name="def">陷阱定义。</param>
    /// <param name="context">本次触发的只读快照。</param>
    /// <returns>成功调用返回 true；缺失处理器或发生受保护脚本异常返回 false。</returns>
    internal bool TriggerTrapScript(TrapDef def, TrapTriggerDto context)
    {
        if (def.ScriptId is not {} scriptId || _missingTrapHandlers.Contains(scriptId)) return false;
        if (!_trapHandlers.TryGetValue(scriptId, out var callback)) return false;
        try
        {
            callback.Invoke("onTrigger", context);
            return true;
        }
        catch (Exception ex) when (ex is JintException or TimeoutException or InvalidDataException)
        {
            Report(data.Database.Traps.SourceModId(def.Id), def.Id, "onTrigger", ex, scriptId);
            if (Options.StrictThrowOnError) throw;
            return false;
        }
    }

    internal EventScope? ResolveEventScope(int? entityId, string? role)
    {
        if (entityId is not { } id) return null;
        var session = _session!;
        if (!session.ScriptEntities.TryGetRawEntityId(id, out string rawId))
            throw new ArgumentException($"Unknown entity ID {id} for scoped event listener.");
        return new(rawId, string.IsNullOrWhiteSpace(role) ? EventRoles.Any : role);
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

    private sealed record ComponentRegistrationMeta
    {
        public List<string>? Methods { get; init; }
        public List<ComponentEventMeta>? Events { get; init; }
    }

    private sealed record ComponentEventMeta
    {
        public required string EventId { get; init; }
        public string? Phase { get; init; }
        public string? Role { get; init; }
        public int? Priority { get; init; }
    }
}

internal sealed class ScriptCallback(ModScriptContext context, string path, string id, Jint.Native.JsValue fn)
{
    internal Jint.Native.JsValue Invoke(string method, object dto) => context.Invoke(path, id, fn, method, dto);
}

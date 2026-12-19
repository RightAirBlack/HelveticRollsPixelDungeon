using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Mods;
using Jint;
using Jint.Native;
using Jint.Runtime.Interop;

namespace HelveticRolls.Core.Scripting;

/// <summary>单个 Mod 的独立 Jint 脚本引擎上下文；管理沙箱 Bootstrap、加载原子提交与事件订阅上限。</summary>
internal sealed class ModScriptContext : IDisposable
{
    private readonly ModScriptHost _host;
    private readonly GameSession _session;
    private readonly string _modId;
    private readonly Engine _engine;
    private string? _loading;
    private readonly List<Action> _pending = [];
    private readonly HashSet<SubscriptionSlot> _pendingSubscriptions = [];
    private readonly HashSet<SubscriptionSlot> _activeSubscriptions = [];
    private bool _disposed;

    internal ModScriptContext(ModScriptHost host, GameSession session, string modId)
    {
        _host = host;
        _session = session;
        _modId = modId;
        _engine = host.Options.CreateEngine();
    }

    internal void Install()
    {
        var api = new ScriptGameApi(_session, _engine.Constraints.Check);
        var install = _engine.Evaluate(Bootstrap);

        var game = new ClrFunction(_engine, "gameCall", (_, a) => _host.DrawingRoom
            ? throw new InvalidOperationException("The live game API is unavailable while painting a room.")
            : api.Call(a[0].AsString(), a));

        var registerComponent = new ClrFunction(_engine, "registerComponent", (_, a) =>
        {
            if (_loading == null || _host.CallbackDepth != 0)
                throw new InvalidOperationException("Components can only be registered during script loading.");
            string id = a[0].AsString();
            string metaJson = a[1].AsString();
            _pending.Add(_host.PrepareComponentRegistration(id, metaJson, new(this, _loading, id, a[2])));
            return JsValue.Undefined;
        });

        var registerPainter = new ClrFunction(_engine, "registerPainter", (_, a) =>
        {
            if (_loading == null || _host.CallbackDepth != 0)
                throw new InvalidOperationException("Room painters can only be registered during script loading.");
            string id = a[0].AsString();
            _pending.Add(_host.PreparePainterRegistration(id, new(this, _loading, id, a[1])));
            return JsValue.Undefined;
        });

        var registerTrapHandler = new ClrFunction(_engine, "registerTrapHandler", (_, a) =>
        {
            if (_loading == null || _host.CallbackDepth != 0)
                throw new InvalidOperationException("Trap handlers can only be registered during script loading.");
            string id = a[0].AsString();
            _pending.Add(_host.PrepareTrapHandlerRegistration(id, new(this, _loading, id, a[1])));
            return JsValue.Undefined;
        });

        var subscribeEvent = new ClrFunction(_engine, "subscribeEvent", (_, a) => SubscribeFromJs(a));

        _engine.Call(install, [game, registerComponent, registerPainter, subscribeEvent, registerTrapHandler]);
    }

    private JsValue SubscribeFromJs(JsValue[] args)
    {
        if (_disposed) return new ClrFunction(_engine, "off", (_, _) => JsValue.Undefined);
        if (_host.DrawingRoom)
            throw new InvalidOperationException("Event subscriptions cannot be created while painting a room.");

        string eventId = args[0].AsString();
        if (!ScriptGameApi.IsValidNamespacedId(eventId))
            throw new ArgumentException($"Event ID must be 'namespace:local_name', got '{eventId}'.");
        string phase = args[1].AsString();
        if (phase is not (EventPhases.Before or EventPhases.After))
            throw new ArgumentException($"Invalid event phase '{phase}'.");
        int priority = args[2].IsNumber() ? (int)Math.Truncate(args[2].AsNumber()) : EventPriority.Normal;
        bool once = args[3].IsBoolean() && args[3].AsBoolean();
        int? entityId = args[4].IsNumber() ? (int)Math.Truncate(args[4].AsNumber()) : null;
        string? role = args[5].IsString() ? args[5].AsString() : null;
        JsValue handler = args[6];

        EventScope? scope = _host.ResolveEventScope(entityId, role);
        string sourcePath = _loading ?? "<runtime>";
        var slot = new SubscriptionSlot(s =>
        {
            _pendingSubscriptions.Remove(s);
            _activeSubscriptions.Remove(s);
        });

        void Activate()
        {
            _pendingSubscriptions.Remove(slot);
            if (_disposed || slot.IsDisposed) return;
            if (_activeSubscriptions.Count >= ModScriptHost.MaxActiveSubscriptionsPerMod)
                throw new InvalidOperationException($"Mod '{_modId}' exceeded maximum active event subscriptions ({ModScriptHost.MaxActiveSubscriptionsPerMod}).");
            _activeSubscriptions.Add(slot);
            var callback = new ScriptCallback(this, sourcePath, eventId, handler);
            var busSub = _session.GameplayEvents.Subscribe(eventId, evt =>
            {
                if (once) slot.Dispose();
                var result = callback.Invoke("event", evt.ToScriptSnapshot(_session.ScriptEntities));
                if (phase == EventPhases.Before && result.IsString())
                {
                    using var doc = JsonDocument.Parse(result.AsString());
                    evt.ApplyScriptMutation(doc.RootElement);
                }
            }, phase, priority, scope, once);
            slot.Bind(busSub);
        }

        if (_loading != null && _host.CallbackDepth == 0)
        {
            if (_activeSubscriptions.Count + _pendingSubscriptions.Count >= ModScriptHost.MaxActiveSubscriptionsPerMod)
                throw new InvalidOperationException($"Mod '{_modId}' exceeded maximum active event subscriptions ({ModScriptHost.MaxActiveSubscriptionsPerMod}).");
            _pendingSubscriptions.Add(slot);
            _pending.Add(Activate);
        }
        else
            Activate();

        return new ClrFunction(_engine, "off", (_, _) =>
        {
            slot.Dispose();
            return JsValue.Undefined;
        });
    }

    internal void Load(ModScriptFile file)
    {
        _loading = file.Path;
        try
        {
            if (file.Error != null) throw new InvalidDataException(file.Error);
            _engine.Execute(file.Source!, file.Path);
            // 整个文件执行成功才提交注册，失败的半个文件不会覆盖前一个 Mod。
            foreach (var commit in _pending) commit();
        }
        catch (Exception ex)
        {
            _host.Report(_modId, file.Path, "load", ex);
            if (_host.Options.StrictThrowOnError) throw;
        }
        finally { _loading = null; _pending.Clear(); _pendingSubscriptions.Clear(); }
    }

    internal JsValue Invoke(string path, string id, JsValue fn, string method, object dto)
    {
        if (_disposed) return JsValue.Undefined;
        _host.CallbackDepth++;
        try
        {
            // 发布事件和 game 调用可同步进入另一个 Mod；跨引擎调用同样限制深度。
            if (_host.CallbackDepth > _host.Options.RecursionDepth)
                throw new InvalidOperationException("Script callback nesting limit exceeded.");
            // 参数、拦截字段读回和脚本回调都在同一个受限调用内执行；异常时不提交任何改写。
            return _engine.Call(fn, [method, JsonSerializer.Serialize(dto, ScriptGameApi.Json)]);
        }
        catch (Exception ex)
        {
            bool isEvent = method == "event";
            _host.Report(_modId, path, isEvent ? id : method, ex,
                behaviorId: isEvent ? null : id,
                hookName: isEvent ? id : null);
            if (_host.Options.StrictThrowOnError) throw;
            return JsValue.Undefined;
        }
        finally { _host.CallbackDepth--; }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var sub in _pendingSubscriptions.ToArray()) sub.Dispose();
        _pendingSubscriptions.Clear();
        foreach (var sub in _activeSubscriptions.ToArray()) sub.Dispose();
        _activeSubscriptions.Clear();
        _pending.Clear();
        _engine.Dispose();
    }

    private sealed class SubscriptionSlot(Action<SubscriptionSlot> onDispose) : IDisposable
    {
        private IDisposable? _inner;
        internal bool IsDisposed { get; private set; }

        internal void Bind(IDisposable inner)
        {
            if (IsDisposed) { inner.Dispose(); return; }
            _inner = inner;
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _inner?.Dispose();
            _inner = null;
            onDispose(this);
        }
    }

    private const string Bootstrap = """
        (call, registerComponent, registerPainter, subscribeEvent, registerTrapHandler) => {
            const {freeze, keys, create, defineProperty} = Object;
            const {parse, stringify} = JSON;
            const {isFinite, isSafeInteger} = Number, {min, max, trunc, imul} = Math;
            const {isArray} = Array;

            function readonly(value) {
                if (value !== null && typeof value === 'object') {
                    const names = keys(value);
                    for (let i = 0; i < names.length; i++) readonly(value[names[i]]);
                    freeze(value);
                }
                return value;
            }

            const game = create(null), mod = create(null);
            for (const name of ['getHero','getActor','getTile','getFacilityAt','findNearestFacility'])
                game[name] = (...args) => readonly(parse(call(name, ...args)));
            for (const name of ['dealDamage','heal','applyBuff','spawnMob','giveItem','log','randomInt'])
                game[name] = (...args) => call(name, ...args);
            game.logKey = (key, args = {}) => call('logKey', key, stringify(args));

            function checkAudioOpts(opts) {
                if (opts != null && (typeof opts !== 'object' || isArray(opts)))
                    throw new TypeError('Audio options must be an object.');
            }
            game.playSound = (id, opts) => {
                checkAudioOpts(opts);
                return call('playSound', id, opts == null ? '' : stringify(opts));
            };
            game.playMusic = (id, opts) => {
                checkAudioOpts(opts);
                return call('playMusic', id, opts == null ? '' : stringify(opts));
            };
            game.stopMusic = fadeSec => fadeSec === undefined ? call('stopMusic') : call('stopMusic', fadeSec);
            game.restoreMusic = fadeSec => fadeSec === undefined ? call('restoreMusic') : call('restoreMusic', fadeSec);

            game.events = freeze({
                emit: (eventId, payload = {}) => {
                    if (payload == null || typeof payload !== 'object' || isArray(payload))
                        throw new TypeError('Custom event payload must be an object.');
                    return call('emitEvent', eventId, stringify(payload));
                }
            });

            game.entities = freeze({
                triggerEvent: (entityId, eventId) => call('entityTriggerEvent', entityId, eventId),
                addGroup: (entityId, groupId) => call('entityAddGroup', entityId, groupId),
                removeGroup: (entityId, groupId) => call('entityRemoveGroup', entityId, groupId),
                hasGroup: (entityId, groupId) => call('entityHasGroup', entityId, groupId),
                getProp: (entityId, key) => parse(call('entityGetProp', entityId, key)),
                setProp: (entityId, key, val) => {
                    if (val === undefined) throw new TypeError('Blackboard value cannot be undefined.');
                    return call('entitySetProp', entityId, key, stringify(val));
                },
                removeProp: (entityId, key) => call('entityRemoveProp', entityId, key),
                hasIntrinsic: (entityId, intrinsicId) => call('entityHasIntrinsic', entityId, intrinsicId),
                getIntrinsic: (entityId, intrinsicId) => parse(call('entityGetIntrinsic', entityId, intrinsicId)),
                setIntrinsicBase: (entityId, intrinsicId, val) => call('entitySetIntrinsicBase', entityId, intrinsicId, val === undefined || val === null ? 'null' : stringify(val)),
                addIntrinsicModifier: (entityId, sourceId, intrinsicId, op, val = null, priority = 0) => call('entityAddIntrinsicModifier', entityId, sourceId, intrinsicId, op, val === undefined || val === null ? 'null' : stringify(val), priority),
                removeIntrinsicSource: (entityId, sourceId) => call('entityRemoveIntrinsicSource', entityId, sourceId)
            });

            function makeMutableBeforeEvent(rawEvent) {
                rawEvent.cancel = () => { rawEvent.cancelled = true; };
                return rawEvent;
            }

            const COMPONENT_METHODS = [
                'onAttach', 'onDetach',
                'canUse', 'use',
                'takeTurn', 'onHit', 'onDamaged', 'onDeath',
                'apply', 'tick', 'onTerrain', 'remove',
                'onInteract'
            ];

            mod.registerComponent = (id, spec) => {
                if (typeof id !== 'string' || !id.includes(':'))
                    throw new TypeError("Component ID must be 'namespace:local_name'.");
                if (spec == null || typeof spec !== 'object' || isArray(spec))
                    throw new TypeError('Expected a component spec object.');

                const methods = [];
                for (let i = 0; i < COMPONENT_METHODS.length; i++) {
                    const m = COMPONENT_METHODS[i];
                    if (typeof spec[m] === 'function') methods.push(m);
                }

                const eventMeta = [];
                const handlers = create(null);
                if (spec.events != null) {
                    if (typeof spec.events !== 'object' || isArray(spec.events))
                        throw new TypeError('Component spec.events must be an object map.');
                    const evKeys = keys(spec.events);
                    for (let i = 0; i < evKeys.length; i++) {
                        const evId = evKeys[i];
                        const entry = spec.events[evId];
                        let phase = 'after', role = 'any', priority = 0, handle;
                        if (typeof entry === 'function') {
                            handle = entry;
                        } else if (entry != null && typeof entry === 'object' && typeof entry.handle === 'function') {
                            if (entry.phase !== undefined) phase = entry.phase;
                            if (entry.role !== undefined) role = entry.role;
                            if (entry.priority !== undefined) priority = entry.priority;
                            handle = entry.handle;
                        } else {
                            throw new TypeError('Invalid event handler entry on component ' + id);
                        }
                        eventMeta.push({eventId: evId, phase, role, priority});
                        handlers[evId + '|' + phase] = handle;
                    }
                }

                registerComponent(id, stringify({methods, events: eventMeta}), (method, json) => {
                    const payload = parse(json);
                    if (method === 'onEvent') {
                        const h = handlers[payload.eventId + '|' + payload.phase];
                        if (!h) return;
                        const ev = payload.phase === 'before'
                            ? makeMutableBeforeEvent(payload.event)
                            : readonly(payload.event);
                        const ctx = freeze({
                            eventId: payload.eventId,
                            phase: payload.phase,
                            entityId: payload.entityId,
                            defId: payload.defId,
                            config: readonly(payload.config),
                            event: ev
                        });
                        h.call(spec, ctx);
                        if (payload.phase === 'before') return stringify(ev);
                        return;
                    }
                    const fn = spec[method];
                    if (fn === undefined) return method === 'canUse';
                    const result = fn.call(spec, payload);
                    if (method === 'canUse') return result === true;
                    if (method === 'takeTurn') return result === true;
                });
            };

            function subscribe(eventId, defaultPhase, fn, opts, onceOverride) {
                if (typeof eventId !== 'string' || !eventId.includes(':'))
                    throw new TypeError("Event ID must be 'namespace:local_name'.");
                if (typeof fn !== 'function') throw new TypeError('Expected an event handler function.');
                if (opts != null && (typeof opts !== 'object' || isArray(opts)))
                    throw new TypeError('Subscription options must be an object.');

                const phase = opts && opts.phase !== undefined ? opts.phase : defaultPhase;
                const priority = opts && opts.priority !== undefined ? opts.priority : 0;
                const once = onceOverride !== undefined ? onceOverride : Boolean(opts && opts.once);
                const entityId = opts && opts.entityId !== undefined ? opts.entityId : null;
                const role = opts && opts.role !== undefined ? opts.role : 'any';

                return subscribeEvent(eventId, phase, priority, once, entityId, role, (_, json) => {
                    const raw = parse(json);
                    if (phase === 'before') {
                        const ev = makeMutableBeforeEvent(raw);
                        fn(ev);
                        return stringify(ev);
                    }
                    fn(readonly(raw));
                });
            }

            mod.events = freeze({
                on: (eventId, fn, opts) => subscribe(eventId, 'after', fn, opts, undefined),
                onBefore: (eventId, fn, opts) => subscribe(eventId, 'before', fn, opts, undefined),
                once: (eventId, fn, opts) => subscribe(eventId, 'after', fn, opts, true)
            });

            mod.registerRoomPainter = (id, fn) => {
                if (typeof fn !== 'function') throw new TypeError('Expected a room painter function');
                registerPainter(id, (_, json) => {
                    const room = parse(json);
                    let state = room.seed;
                    room.randomInt = max => {
                        if (!isSafeInteger(max) || max < 1 || max > 2147483647) throw new RangeError('Invalid random bound');
                        state = (imul(state, 1664525) + 1013904223) >>> 0;
                        return trunc(state / 4294967296 * max);
                    };
                    room.chance = p => {
                        if (!isFinite(p) || p <= 0) return false;
                        if (p >= 1) return true;
                        state = (imul(state, 1664525) + 1013904223) >>> 0;
                        return (state / 4294967296) < p;
                    };
                    room.pick = list => {
                        if (!isArray(list) || list.length === 0) throw new RangeError('Expected a non-empty array');
                        return list[room.randomInt(list.length)];
                    };
                    const result = fn(readonly(room));
                    const plan = isArray(result) ? {cells: result} : result;
                    if (!plan || typeof plan !== 'object' ||
                        (plan.cells !== undefined && (!isArray(plan.cells) || plan.cells.length > room.width * room.height)))
                        throw new TypeError('Expected a bounded list of room cells');
                    if (plan.supplies !== undefined && (!isArray(plan.supplies) || plan.supplies.length > 8))
                        throw new TypeError('Expected a bounded list of room supplies');
                    return stringify(plan);
                });
            };

            mod.registerTrapHandler = (id, fn) => {
                if (typeof fn !== 'function') throw new TypeError('Expected a trap handler function');
                registerTrapHandler(id, (_, json) => {
                    fn(readonly(parse(json)));
                });
            };

            defineProperty(globalThis, 'mod', {value: freeze(mod)});
            defineProperty(globalThis, 'game', {value: freeze(game)});
        }
        """;
}

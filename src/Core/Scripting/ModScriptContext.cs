using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Mods;
using Jint;
using Jint.Native;
using Jint.Runtime.Interop;

namespace HelveticRolls.Core.Scripting;

internal sealed class ModScriptContext : IDisposable
{
    private readonly ModScriptHost _host;
    private readonly string _modId;
    private readonly Engine _engine;
    private string? _loading;
    private readonly List<Action> _pending = [];
    private bool _disposed;

    internal ModScriptContext(ModScriptHost host, string modId)
    {
        _host = host;
        _modId = modId;
        _engine = host.Options.CreateEngine();
    }

    internal void Install(GameSession session)
    {
        var api = new ScriptGameApi(session, _engine.Constraints.Check);
        // 原生函数只接收 JsValue；闭包持有的会话和 API 从未成为脚本属性。
        // 安装器保存 JSON.parse / Object.freeze 等原始函数，不依赖 Mod 改写后的全局变量。
        var install = _engine.Evaluate(Bootstrap);
        var game = new ClrFunction(_engine, "gameCall", (_, a) => _host.DrawingRoom
            ? throw new InvalidOperationException("The live game API is unavailable while painting a room.")
            : api.Call(a[0].AsString(), a));
        var register = new ClrFunction(_engine, "register", (_, a) =>
        {
            if (_loading == null || _host.CallbackDepth != 0)
                throw new InvalidOperationException("Callbacks can only be registered during script loading.");
            string id = a[1].AsString();
            _pending.Add(_host.PrepareRegistration(a[0].AsString(), id, new(this, _loading, id, a[2])));
            return JsValue.Undefined;
        });
        _engine.Call(install, [game, register]);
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
        finally { _loading = null; _pending.Clear(); }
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
            // 参数、拦截字段读回和脚本 getter 都在同一个受限调用内执行。
            // 仅在调用成功后采纳返回的布尔值或整数；异常时保留上一处理器的结果。
            return _engine.Call(fn, [method, JsonSerializer.Serialize(dto, ScriptGameApi.Json)]);
        }
        catch (Exception ex)
        {
            bool hook = method is "event" or "onBeforeDamage" or "onBeforeTurn" or "onBeforeItemUse";
            _host.Report(_modId, path, hook ? id : method, ex, behaviorId: hook ? null : id, hookName: hook ? id : null);
            if (_host.Options.StrictThrowOnError) throw;
            return JsValue.Undefined;
        }
        finally { _host.CallbackDepth--; }
    }

    public void Dispose()
    {
        _disposed = true;
        _engine.Dispose();
    }

    private const string Bootstrap = """
        (call, register) => {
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

            function bind(kind, id, methods) {
                if (methods == null || typeof methods !== 'object') throw new TypeError('Expected a behavior object');
                if (kind === 'item' && typeof methods.use !== 'function') throw new TypeError('Expected a use method');
                if (kind === 'facility' && typeof methods.onInteract !== 'function') throw new TypeError('Expected an onInteract method');
                register(kind, id, (method, json) => {
                    const fn = methods[method];
                    if (fn === undefined) return method === 'canUse';
                    const result = fn.call(methods, parse(json));
                    if (method === 'canUse') return result === true;
                    if (method === 'takeTurn') return result !== false;
                });
            }
            mod.registerItemBehavior = (id, b) => bind('item', id, b);
            mod.registerMobBehavior = (id, b) => bind('mob', id, b);
            mod.registerBuffBehavior = (id, b) => bind('buff', id, b);
            mod.registerFacilityBehavior = (id, b) => bind('facility', id, b);
            mod.registerRoomPainter = (id, fn) => {
                if (typeof fn !== 'function') throw new TypeError('Expected a room painter function');
                register('room', id, (_, json) => {
                    const room = parse(json);
                    let state = room.seed;
                    // 画笔只消耗独立随机流，不改变游戏会话或其他房间的抽签。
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
            mod.onEvent = (name, fn) => {
                if (typeof fn !== 'function') throw new TypeError('Expected an event handler function');
                register('event', name, (_, json) => { fn(readonly(parse(json))); });
            };
            for (const name of ['onBeforeDamage','onBeforeTurn','onBeforeItemUse']) {
                mod[name] = fn => {
                    if (typeof fn !== 'function') throw new TypeError('Expected an interceptor function');
                    register('hook', name, (_, json) => {
                        const ctx = parse(json);
                        fn(ctx);
                        if (ctx.cancelled === true) return true;
                        if (name === 'onBeforeDamage' && isFinite(ctx.damage))
                            return max(0, min(2147483647, trunc(ctx.damage)));
                        return false;
                    });
                };
            }
            defineProperty(globalThis, 'mod', {value: freeze(mod)});
            defineProperty(globalThis, 'game', {value: freeze(game)});
        }
        """;
}

internal sealed class ScriptCallback(ModScriptContext context, string path, string id, JsValue fn)
{
    internal JsValue Invoke(string method, object dto) => context.Invoke(path, id, fn, method, dto);
}

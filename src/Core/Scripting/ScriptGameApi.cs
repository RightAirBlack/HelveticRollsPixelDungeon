using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using Jint;
using Jint.Native;

namespace HelveticRolls.Core.Scripting;

internal sealed class ScriptGameApi(GameSession session, Action checkBudget)
{
    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private ScriptEntityRegistry Ids => session.ScriptEntities;
    private Hero? Hero => session.Hero?.Map == null ? null : session.Hero;
    private Character? Living(int id) => session.State == SessionState.Playing &&
        Ids.Actor(session, id) is { IsAlive: true } actor ? actor : null;

    // 入参只读取原生标量，不对脚本对象调用 ToObject、反射或隐式类型转换。
    internal JsValue Call(string name, JsValue[] args)
    {
        int Int(int i)
        {
            if (i < args.Length && args[i].IsNumber() && args[i].AsNumber() is var n &&
                n == Math.Truncate(n) && n is >= int.MinValue and <= int.MaxValue) return (int)n;
            throw new ArgumentException($"Argument {i} to {name} must be an integer.");
        }
        float Float(int i)
        {
            if (i < args.Length && args[i].IsNumber() && args[i].AsNumber() is var n && double.IsFinite(n))
                return (float)n;
            throw new ArgumentException($"Argument {i} to {name} must be a finite number.");
        }
        string Str(int i) => i < args.Length && args[i].IsString() ? args[i].AsString()
            : throw new ArgumentException($"Argument {i} to {name} must be a string.");
        GridPoint Point(int i) => new(Int(i), Int(i + 1));
        switch (name)
        {
            case "dealDamage":
                var target = Living(Int(1));
                int amount = Int(2);
                int sourceId = args.Length > 3 && !args[3].IsNull() ? Int(3) : 0;
                string kind = args.Length > 4 ? Str(4) : "script";
                var source = Living(sourceId);
                if (target == null || amount <= 0 || sourceId != 0 && source == null) return false;
                target.Damage(amount, kind, source);
                return true;
            case "heal":
                if (Living(Int(1)) is not {} patient || Int(2) <= 0) return false;
                patient.Heal(Int(2), "script");
                return true;
            case "applyBuff":
                if (Living(Int(1)) is not {} owner || !session.Database.Buffs.TryGet(Str(2), out _)) return false;
                int? duration = args.Length > 3 ? Int(3) : null;
                if (duration is <= 0) return false;
                owner.ApplyBuff(Str(2), duration);
                return true;
            case "spawnMob":
                var pos = Point(2);
                if (Hero == null || session.State != SessionState.Playing || !session.Database.Mobs.TryGet(Str(1), out _)
                    || !session.Map.Contains(pos) || !session.Map.IsPassable(pos) || session.Map.BlockingActorAt(pos) != null)
                    return JsValue.Null;
                return Ids.ActorId(session.SpawnMob(Str(1), pos).Id);
            case "giveItem":
                return GiveItem(Int(1), Str(2), Int(3));
            case "randomInt": return session.Random.NextInt(Int(1), Int(2));
            case "log":
                session.Events.Publish(new GameMessageEvent(Str(1)));
                return JsValue.Undefined;
            case "logKey":
                var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Str(2));
                if (values?.Values.Any(v => v.ValueKind is JsonValueKind.Array or JsonValueKind.Object) == true)
                    throw new ArgumentException("Log arguments must be scalar values.");
                session.Events.Publish(new GameMessageEvent(session.Localization.T(Str(1), values)));
                return JsValue.Undefined;
            case "getHero":
                return Snapshot(Hero is {} h ? new HeroSnapshotDto(Ids.ActorId(h.Id), h.Def.Id, h.Position.X,
                    h.Position.Y, h.Hp, h.MaxHp, h.Level, session.Map.Depth, h.Stats.GetFinal(BaseStatIds.Hunger)) : null);
            case "getActor":
                if (args.Length < 2 || args[1].IsNull() || args[1].IsUndefined()) return Snapshot(null);
                int id = Int(1);
                return Snapshot(Ids.Actor(session, id) is {} a ? new ActorSnapshotDto(id, a.Def.Id, a is Hero,
                    a.Position.X, a.Position.Y, a.Hp, a.MaxHp, a.IsAlive) : null);
            case "getTile":
            case "getFacilityAt":
            case "findNearestFacility":
                var q = Point(1);
                if (Hero == null || !session.Map.Contains(q)) return Snapshot(null);
                var map = session.Map;
                if (name == "getTile")
                    return Snapshot(new TileSnapshotDto(q.X, q.Y, map[q].ToString(), map.IsPassable(q),
                        !map.BlocksVision(q), map.Visible[map.Index(q)], map.Explored[map.Index(q)]));
                FacilityInstance? facility;
                if (name == "getFacilityAt") map.TryGetFacilityAt(q, out facility);
                else
                {
                    string filter = Str(3);
                    facility = map.FindNearestFacility(q, f => f.Def.Id == filter || f.Def.Tags.Contains(filter));
                }
                return Snapshot(facility is {} f ? new FacilitySnapshotDto(Ids.FacilityId(f), f.Def.Id,
                    f.Position.X, f.Position.Y, f.State, f.IsBlockingMovement, f.IsBlockingVision) : null);
            case "playSound":
                return PlaySound(Str(1), args.Length > 2 && args[2].IsString() ? args[2].AsString() : "");
            case "playMusic":
                return PlayMusic(Str(1), args.Length > 2 && args[2].IsString() ? args[2].AsString() : "");
            case "stopMusic":
                float? stopFade = args.Length > 1 && !args[1].IsNull() && !args[1].IsUndefined()
                    ? Math.Clamp(Float(1), 0f, 5f) : null;
                session.Events.Publish(new StopMusicEvent(stopFade));
                return JsValue.Undefined;
            case "restoreMusic":
                float? restoreFade = args.Length > 1 && !args[1].IsNull() && !args[1].IsUndefined()
                    ? Math.Clamp(Float(1), 0f, 5f) : null;
                session.Events.Publish(new RestoreMusicEvent(restoreFade));
                return JsValue.Undefined;
            default: throw new ArgumentException($"Unknown game API: {name}.");
        }
    }

    private static Dictionary<string, JsonElement>? ParseAudioOptions(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
            ?? throw new ArgumentException("Audio options must be an object.");
    }

    private static float ReadFiniteFloat(Dictionary<string, JsonElement> opts, string key, float min, float max)
    {
        if (!opts[key].TryGetDouble(out double raw) || !double.IsFinite(raw))
            throw new ArgumentException($"Audio option '{key}' must be a finite number.");
        return (float)Math.Clamp(raw, min, max);
    }

    private bool PlaySound(string soundId, string optsJson)
    {
        if (!session.Database.Sounds.TryGet(soundId, out _)) return false;
        var opts = ParseAudioOptions(optsJson);
        float volume = 1f;
        float? pitch = null;
        float delay = 0f;
        GridPoint? pos = null;

        if (opts != null)
        {
            if (opts.ContainsKey("volume")) volume = ReadFiniteFloat(opts, "volume", 0.01f, 2f);
            if (opts.ContainsKey("pitch")) pitch = ReadFiniteFloat(opts, "pitch", 0.5f, 2f);
            if (opts.ContainsKey("delay")) delay = ReadFiniteFloat(opts, "delay", 0f, 2f);
            bool hasX = opts.ContainsKey("x");
            bool hasY = opts.ContainsKey("y");
            if (hasX != hasY)
                throw new ArgumentException("Audio options 'x' and 'y' must be provided together.");
            if (hasX)
            {
                if (!opts["x"].TryGetInt32(out int x) || !opts["y"].TryGetInt32(out int y))
                    throw new ArgumentException("Audio options 'x' and 'y' must be integers.");
                var candidate = new GridPoint(x, y);
                if (Hero == null || !session.Map.Contains(candidate)) return false;
                pos = candidate;
            }
        }

        session.Events.Publish(new PlaySoundEvent(soundId, volume, pitch, delay, pos));
        return true;
    }

    private bool PlayMusic(string musicId, string optsJson)
    {
        if (!session.Database.Music.TryGet(musicId, out _)) return false;
        var opts = ParseAudioOptions(optsJson);
        float volume = 1f;
        float? fade = null;
        bool? loop = null;

        if (opts != null)
        {
            if (opts.ContainsKey("volume")) volume = ReadFiniteFloat(opts, "volume", 0.01f, 2f);
            if (opts.ContainsKey("fade")) fade = ReadFiniteFloat(opts, "fade", 0f, 5f);
            if (opts.TryGetValue("loop", out var loopVal))
            {
                loop = loopVal.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw new ArgumentException("Audio option 'loop' must be a boolean.")
                };
            }
        }

        session.Events.Publish(new PlayMusicEvent(musicId, volume, fade, loop));
        return true;
    }

    private static string Snapshot(object? value) => JsonSerializer.Serialize(value, Json);

    private bool GiveItem(int actorId, string itemId, int count)
    {
        if (count <= 0 || Living(actorId) is not Hero hero || !session.Database.Items.TryGet(itemId, out var def) || def.IsDeveloper)
            return false;
        var inventory = hero.Inventory;
        if (def.Stackable) return inventory.Add(session.CreateItem(itemId, count));
        if (count > inventory.FreeSlotsFor(def)) return false;
        // 背包容量也可由数据包扩展。批量创建期间检查脚本预算，整批准备完成后才写入背包。
        List<ItemInstance> batch = [];
        for (int i = 0; i < count; i++)
        {
            if (i % 64 == 0) checkBudget();
            batch.Add(session.CreateItem(itemId));
        }
        checkBudget();
        foreach (var item in batch) inventory.Add(item);
        return true;
    }
}

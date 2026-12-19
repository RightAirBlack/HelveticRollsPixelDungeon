using HelveticRolls.Core.Actors;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>将角色当前生效的内在能力（移动、解剖、心智与生理材质）格式化为本地化简短摘要。</summary>
internal static class CharacterIntrinsicFormatter
{
    internal static string FormatSummary(GameApp app, Character character)
    {
        var items = new List<string>(8);

        if (character.IsFlying) items.Add(app.Text("intrinsic.flyable"));
        if (character.IsPhasing) items.Add(app.Text("intrinsic.phasing"));
        if (character.IsAquatic) items.Add(app.Text("intrinsic.aquatic"));
        else if (character.CanSwim) items.Add(app.Text("intrinsic.swimmable"));

        items.Add($"{app.Text("intrinsic.hand")}×{character.Hands}");
        if (!string.IsNullOrEmpty(character.BrainLevel))
            items.Add(app.Text($"intrinsic.brain.{character.BrainLevel}"));

        if (!character.HasEyes) items.Add(app.Text("intrinsic.eyeless"));
        if (character.IsUndead) items.Add(app.Text("intrinsic.undead"));
        if (character.IsInorganic) items.Add(app.Text("intrinsic.inorganic"));
        if (character.IsConstruct) items.Add(app.Text("intrinsic.construct"));
        if (character.IsBreathless) items.Add(app.Text("intrinsic.breathless"));
        if (character.CanOpenDoors && (character.Hands <= 0 || character.IsMindless))
            items.Add(app.Text("intrinsic.can_open_doors"));

        return string.Join("、", items);
    }
}

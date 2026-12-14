using HelveticRolls.Core.Common;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Commands;

/// <summary>玩家意图。键盘、触屏或 Mod 可构造指令，执行时由核心层校验当前世界状态。</summary>
public interface IGameCommand { }

/// <summary>Direction 是相对当前格的位移；交互与投掷的 Target 则是绝对格坐标。</summary>
public sealed record MoveCommand(GridPoint Direction) : IGameCommand;
public sealed record ConfirmStepCommand(GridPoint Target) : IGameCommand;
public sealed record WaitCommand : IGameCommand;
public sealed record SearchCommand : IGameCommand;
public sealed record InteractCommand(GridPoint Target) : IGameCommand;
public sealed record CloseCellBlockCommand(GridPoint Target) : IGameCommand;

// 物品指令引用背包内的实例标识，同种物品的不同实例可以独立操作。
public sealed record UseItemCommand(string ItemInstanceId) : IGameCommand;
public sealed record EquipItemCommand(string ItemInstanceId) : IGameCommand;
public sealed record DropItemCommand(string ItemInstanceId) : IGameCommand;
public sealed record ThrowItemCommand(string ItemInstanceId, GridPoint Target) : IGameCommand;

public sealed record DescendCommand : IGameCommand;
public sealed record AscendCommand : IGameCommand;

public sealed record SwitchWeaponCommand : IGameCommand;
public sealed record EquipItemToSlotCommand(string ItemInstanceId, EquipmentSlot Slot) : IGameCommand;
public sealed record ReloadGunCommand(string ItemInstanceId) : IGameCommand;
public sealed record ShootGunCommand(string ItemInstanceId, GridPoint Target) : IGameCommand;
public sealed record ZapWandCommand(string ItemInstanceId, GridPoint Target) : IGameCommand;
public sealed record ActivateArtifactCommand(string ItemInstanceId, GridPoint? Target = null) : IGameCommand;
public sealed record CraftAlchemyCommand(string RecipeId, IReadOnlyList<string> IngredientItemIds) : IGameCommand;
public sealed record EnergizeItemCommand(string ItemInstanceId) : IGameCommand;

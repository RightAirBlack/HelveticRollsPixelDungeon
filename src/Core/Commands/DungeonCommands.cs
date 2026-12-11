using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Commands;

public sealed record MoveToCommand(GridPoint Target) : IGameCommand;
public sealed record MeleeAttackCommand(GridPoint Target) : IGameCommand;
public sealed record PickUpCommand(string? ItemInstanceId = null) : IGameCommand;
public sealed record UseItemOnCommand(string ItemInstanceId, string TargetItemInstanceId, string? ChoiceParam = null) : IGameCommand;
public sealed record UnequipItemCommand(string ItemInstanceId) : IGameCommand;

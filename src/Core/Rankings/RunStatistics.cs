namespace HelveticRolls.Core.Rankings;

/// <summary>
/// 记录单局冒险中的实时统计与致死原因，随存档持久化并在通关或阵亡时写入排行榜。
/// </summary>
public sealed class RunStatistics
{
    public int DeepestFloor { get; set; } = 1;
    public int EnemiesSlain { get; set; }
    public int BossesSlain { get; set; }
    public int GoldCollected { get; set; }
    public int FoodEaten { get; set; }
    public int ItemsCrafted { get; set; }
    public string? DeathCauseId { get; set; }
    public string? DeathCauseKind { get; set; }
}

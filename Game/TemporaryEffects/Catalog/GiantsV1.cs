namespace AtS.GGintegration.Game;

internal static class GiantsV1
{
    public const int Seconds = TemporaryEffectCatalog.DurationSeconds;
    public const string Title = "Великаны";
    public const int Scale = 2;
    public const int MovementPercent = 20;
    public const int CapacityPercent = 50;
    public const int ProductionPenaltyPercent = 10;
    public static readonly string Detail = $"Все жители, включая новоприбывших, становятся вдвое больше. Они ходят на {MovementPercent}% быстрее и переносят на {CapacityPercent}% больше груза, но скорость производства снижается на {ProductionPenaltyPercent}%.";
}

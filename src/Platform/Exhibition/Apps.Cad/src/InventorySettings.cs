namespace _42.Platform.Exhibition.Apps.Cad;

// inventory of the Department: the anvils in stock and when to order more, in tons. A ton has fractions.
public sealed record InventorySettings(double? AnvilStockTons, double? ReorderAtTons);

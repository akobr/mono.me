namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

public record UrgentOrder(string Number, int Quantity, string Reason) : Order(Number, Quantity);

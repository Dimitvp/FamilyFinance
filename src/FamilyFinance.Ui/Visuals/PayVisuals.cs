namespace FamilyFinance.Ui.Visuals;

/// <summary>
/// Names and colours for where the gross salary goes. Okabe-Ito colours, chosen so that no two neighbours
/// in the bar are a red/green or red/yellow pair; every segment is also labelled with its amount.
/// </summary>
public static class PayVisuals
{
    public static readonly PayGroup Net = new("Нето (на ръка)", "#4DA3FF");
    public static readonly PayGroup IncomeTax = new("Данък ДДФЛ 10 %", "#E69F00");
    public static readonly PayGroup StatePension = new("I стълб — ДОО пенсия", "#56B4E9");
    public static readonly PayGroup SecondPillar = new("II стълб — УПФ", "#CC79A7");
    public static readonly PayGroup Health = new("Здравно (НЗОК)", "#F0E442");
    public static readonly PayGroup OtherSocial = new("Болнични, майчинство, безработица", "#9AA5B4");
    public static readonly PayGroup Insurance = new("Доп. здравна застраховка", "#5F6B7A");
}

public sealed record PayGroup(string Name, string Color);

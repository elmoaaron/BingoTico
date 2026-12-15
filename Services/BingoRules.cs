using System.Security.Cryptography;

namespace BingoTico.Services;

public static class BingoRules
{
    public static int[] CreateCard()
    {
        var card = new int[25];
        for (var col = 0; col < 5; col++)
        {
            var available = Enumerable.Range(col * 15 + 1, 15).ToList();
            for (var row = 0; row < 5; row++)
            {
                if (col == 2 && row == 2) continue;
                var index = RandomNumberGenerator.GetInt32(available.Count);
                card[row * 5 + col] = available[index];
                available.RemoveAt(index);
            }
        }
        return card;
    }

    public static string Ball(int number) => $"{ "BINGO"[(number - 1) / 15] }-{number}";

    public static string Saying(int number) => number switch
    {
        1 => "¡Pura vida!",
        7 => "¡Qué dicha!",
        13 => "¡Más tico que el gallo pinto!",
        22 => "¡Diay, qué bueno!",
        33 => "¡A cachete!",
        44 => "¡Qué chiva!",
        55 => "¡Dele viaje!",
        66 => "¡A pata pelada!",
        75 => "¡Hasta el último grano de café!",
        _ => "¡Que siga la suerte, pura vida!"
    };
}

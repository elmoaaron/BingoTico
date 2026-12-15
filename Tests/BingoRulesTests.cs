using BingoTico.Services;

namespace Tests;

public class BingoRulesTests
{
    [Fact]
    public void CardsHaveCorrectRangesFreeCenterAndNoDuplicates()
    {
        var cards = Enumerable.Range(0, 1000).Select(_ => BingoRules.CreateCard()).ToArray();
        foreach (var card in cards)
        {
            Assert.Equal(0, card[12]);
            Assert.Equal(24, card.Where(n => n != 0).Distinct().Count());
            for (var i = 0; i < 25; i++)
                if (i != 12) Assert.InRange(card[i], i % 5 * 15 + 1, i % 5 * 15 + 15);
        }
        Assert.Equal(cards.Length, cards.Select(c => string.Join(",", c)).Distinct().Count());
    }

}

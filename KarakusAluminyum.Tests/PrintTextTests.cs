using KarakusAluminyum.Web.Services.Documents;
using Xunit;

namespace KarakusAluminyum.Tests;

public sealed class PrintTextTests
{
    [Theory]
    [InlineData("Karacaoğlan Mah. 6252 Sk. No: 3 Bornova / İzmir", "Karacaoğlan Mah. 6252\u00a0Sk. No:\u00a03 Bornova / İzmir")]
    [InlineData("Atatürk Cad. No:12 Kat: 4 D: 8", "Atatürk Cad. No:\u00a012 Kat:\u00a04 D:\u00a08")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Address_KeepsNumberWithItsLabel(string? input, string expected) => Assert.Equal(expected, PrintText.Address(input));

    [Fact]
    public void Address_LeavesOtherColonsAlone() => Assert.Equal("Bina adı: Ege Plaza", PrintText.Address("Bina adı: Ege Plaza"));
}

using GetHelp.Client.Updates;

namespace GetHelp.Client.Tests;

public sealed class UpdateTests {
    private static readonly TimeSpan Kurz = TimeSpan.FromMilliseconds(5);

    [Fact]
    public async Task WartetBisZweimalHintereinanderNiemandSchreibt() {
        var verlauf = new Queue<bool>([true, false, true, false, false, true]);
        Assert.True(await StillesUpdate.FreiAsync(verlauf.Dequeue, Kurz, TimeSpan.FromMinutes(1)));
        Assert.Single(verlauf);
        Assert.False(await StillesUpdate.FreiAsync(() => true, Kurz, TimeSpan.FromMilliseconds(40)));
    }

    [Fact]
    public void ZeichenGiltNurInSeinerSitzung() {
        const int sitzung = 987_654; // So viele gibt es nie, ein laufender Client bleibt unberührt.
        Assert.False(InArbeit.In(sitzung));
        using (var zeichen = new InArbeit(sitzung)) {
            Assert.False(InArbeit.In(sitzung));
            zeichen.Setzen(true);
            Assert.True(InArbeit.In(sitzung));
            Assert.False(InArbeit.In(sitzung + 1));
            zeichen.Setzen(false);
            Assert.False(InArbeit.In(sitzung));
        }
    }

    [Fact]
    public void SitzungenGehenHeilDurchDieBefehlszeile() {
        Assert.Equal([1, 12], Sitzungen.AusText(Sitzungen.AlsText([1, 12])));
        Assert.Equal([3], Sitzungen.AusText("0,-1,x,3,3, 4"));
        Assert.Empty(Sitzungen.AusText(""));
        Assert.Contains(Sitzungen.Eigene(), Sitzungen.MitClient(Environment.ProcessPath!).DefaultIfEmpty(Sitzungen.Eigene()));
        Assert.Empty(Sitzungen.MitClient(@"C:\Woanders\" + Path.GetFileName(Environment.ProcessPath)));
    }

    [Theory]
    [InlineData("/update", true)]
    [InlineData("/starten=1", true)]
    [InlineData("/autostart", false)]
    public void NurSystemDarfEtwasAustauschen(string argument, bool gehoertHierher) =>
        Assert.Equal(gehoertHierher, StillesUpdate.Uebernimmt([argument])); // Als normaler Benutzer geschieht dabei nichts.
}

using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

public class ProfileFileTests
{
    [Fact]
    public void A_profile_survives_a_trip_through_a_file()
    {
        string path = Path.Combine(Path.GetTempPath(), "gh-" + Guid.NewGuid().ToString("N") + DewProfileFile.Extension);
        try
        {
            var p = new DewProfile { Name = "AP155 + 12 in strap", Target = 2.8, Ref = 1, MaxPct = 70, CeilAboveAmbC = 4.5, CeilAbsC = 30, Baseline = 41.5, Frozen = true };
            DewProfileFile.Write(path, p);
            var q = DewProfileFile.Read(path)!;
            Assert.Equal(p.Name, q.Name); Assert.Equal(2.8, q.Target); Assert.Equal(1, q.Ref); Assert.Equal(70, q.MaxPct);
            Assert.Equal(4.5, q.CeilAboveAmbC); Assert.Equal(30, q.CeilAbsC); Assert.Equal(41.5, q.Baseline); Assert.True(q.Frozen);
        }
        finally { try { File.Delete(path); } catch { } }
    }

    [Fact]
    public void A_file_that_is_not_a_profile_is_refused()
    {
        string path = Path.Combine(Path.GetTempPath(), "gh-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "hello world\nnot a profile");
        try { Assert.Null(DewProfileFile.Read(path)); } finally { File.Delete(path); }
    }
}

public class V309LadderTests
{
    [Theory]
    [InlineData(3.5, 0)] [InlineData(3.0, 0)] [InlineData(2.5, 10)] [InlineData(2.0, 10)] [InlineData(1.7, 20)] [InlineData(1.5, 20)]
    [InlineData(1.2, 35)] [InlineData(1.0, 35)] [InlineData(0.7, 60)] [InlineData(0.5, 60)] [InlineData(0.2, 90)] [InlineData(0.0, 90)]
    [InlineData(-0.1, 100)] [InlineData(-3, 100)]
    public void The_simulated_hub_uses_the_stock_ladder(double margin, double pct) => Assert.Equal(pct, SimulatedHub.V309Ladder(margin));
}

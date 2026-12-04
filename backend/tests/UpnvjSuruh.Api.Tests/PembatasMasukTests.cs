using Microsoft.Extensions.Caching.Memory;
using UpnvjSuruh.Api.Auth;

namespace UpnvjSuruh.Api.Tests;

/// <summary>Batas tebakan password per akun.</summary>
public class PembatasMasukTests
{
    private sealed class JamPalsu(DateTimeOffset mulai) : TimeProvider
    {
        private DateTimeOffset _sekarang = mulai;

        public override DateTimeOffset GetUtcNow() => _sekarang;

        public void Maju(TimeSpan berapa) => _sekarang += berapa;
    }

    private static (PembatasMasuk Pembatas, JamPalsu Jam) Buat()
    {
        var jam = new JamPalsu(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        return (new PembatasMasuk(new MemoryCache(new MemoryCacheOptions()), jam), jam);
    }

    [Fact]
    public void SalahKetikBeberapaKaliTidakMengunci()
    {
        var (pembatas, _) = Buat();
        for (var i = 0; i < BatasLaju.GagalMasukPerAkun - 1; i++) pembatas.CatatGagal("2210511087");

        Assert.True(pembatas.Periksa("2210511087").Boleh);
    }

    [Fact]
    public void TerkunciSetelahBatasDanTerbukaSetelahJendelaLewat()
    {
        var (pembatas, jam) = Buat();
        for (var i = 0; i < BatasLaju.GagalMasukPerAkun; i++) pembatas.CatatGagal("2210511087");

        var izin = pembatas.Periksa("2210511087");
        Assert.False(izin.Boleh);
        Assert.Equal(BatasLaju.JendelaGagalMasuk, izin.TungguLagi);

        jam.Maju(BatasLaju.JendelaGagalMasuk);
        Assert.True(pembatas.Periksa("2210511087").Boleh);
    }

    [Fact]
    public void BerhasilMasukMenghapusHitungan()
    {
        var (pembatas, _) = Buat();
        for (var i = 0; i < BatasLaju.GagalMasukPerAkun; i++) pembatas.CatatGagal("081234567890");

        pembatas.Bersihkan("081234567890");

        Assert.True(pembatas.Periksa("081234567890").Boleh);
    }

    [Fact]
    public void HitunganSatuAkunTidakMengunciAkunLain()
    {
        var (pembatas, _) = Buat();
        for (var i = 0; i < BatasLaju.GagalMasukPerAkun; i++) pembatas.CatatGagal("2210511087");

        Assert.True(pembatas.Periksa("2210511088").Boleh);
    }
}

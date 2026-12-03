using UpnvjSuruh.Api.Media;

namespace UpnvjSuruh.Api.Tests;

/// <summary>
/// Aturan menilai teks OCR foto KTM, diuji tanpa Tesseract: teks di sini meniru keluaran OCR
/// yang berantakan seperti aslinya.
/// </summary>
public class AturanKtmTests
{
    private const string Nim = "2210511087";

    [Fact]
    public void KtmYangTerbacaRapiLolos()
    {
        var teks = """
            UNIVERSITAS PEMBANGUNAN NASIONAL "VETERAN" JAKARTA
            KARTU TANDA MAHASISWA
            DINA RAHMAWATI
            NIM 2210511087
            FAKULTAS ILMU KOMPUTER
            """;

        Assert.True(AturanKtm.Nilai(teks, Nim).Lolos);
    }

    [Fact]
    public void NimBerspasiDanHurufMiripAngkaTetapTerbaca()
    {
        var teks = "UPN VETERAN JAKARTA\nNlM : 22I0 5ll O87";

        Assert.True(AturanKtm.Nilai(teks, Nim).Lolos);
    }

    [Fact]
    public void SatuAngkaSalahBacaMasihDitoleransi()
    {
        Assert.True(AturanKtm.Nilai("UPNVJ 2210511081", Nim).Lolos);
    }

    [Fact]
    public void DuaAngkaBerbedaDitolakSebagaiNimTidakCocok()
    {
        var hasil = AturanKtm.Nilai("UPN VETERAN JAKARTA 2210511999", Nim);

        Assert.False(hasil.Lolos);
        Assert.Equal(AturanKtm.AlasanNimTidakCocok, hasil.Alasan);
    }

    [Fact]
    public void KtpDenganNimDiDalamnyaTetapDitolakKarenaBukanKartuUpnvj()
    {
        // KTP DKI: ada JAKARTA, ada deret angka panjang, tapi tidak ada penanda UPNVJ.
        var teks = "PROVINSI DKI JAKARTA\nNIK 3174052210511087\nKARTU TANDA PENDUDUK";

        var hasil = AturanKtm.Nilai(teks, Nim);

        Assert.False(hasil.Lolos);
        Assert.Equal(AturanKtm.AlasanBukanKtm, hasil.Alasan);
    }

    [Fact]
    public void FotoTanpaTeksDitolak()
    {
        Assert.False(AturanKtm.Nilai("", Nim).Lolos);
    }

    [Fact]
    public void UpnSebagaiBagianKataLainTidakDihitung()
    {
        Assert.False(AturanKtm.Nilai("SUPNIK 2210511087", Nim).Lolos);
    }

    [Fact]
    public void PenandaYangSalahBacaUmumTetapDikenali()
    {
        Assert.True(AturanKtm.Nilai("UNIVERSITAS PEMBANGUNAN NASIONAL VETERAM JAKARTA 2210511087", Nim).Lolos);
    }
}

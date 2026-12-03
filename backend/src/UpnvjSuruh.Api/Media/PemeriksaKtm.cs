using System.Diagnostics;
using System.Text;

namespace UpnvjSuruh.Api.Media;

/// <summary>Hasil pemeriksaan otomatis foto KTM.</summary>
/// <param name="Lolos">Benar kalau foto layak diteruskan ke antrean admin.</param>
/// <param name="Alasan">Kalimat untuk pendaftar kalau tidak lolos.</param>
public record HasilPemeriksaanKtm(bool Lolos, string? Alasan)
{
    public static HasilPemeriksaanKtm Ok => new(true, null);
}

/// <summary>
/// Pemeriksa otomatis foto KTM sebelum masuk antrean admin.
/// </summary>
/// <remarks>
/// Ini saringan pertama, bukan verifikasi. Tugasnya cuma menolak unggahan yang jelas bukan
/// KTM UPNVJ (foto selfie, KTP, gambar acak) supaya antrean admin tidak penuh sampah.
/// Keputusan akhir tetap di tangan admin yang melihat fotonya sendiri.
/// </remarks>
public interface IPemeriksaKtm
{
    Task<HasilPemeriksaanKtm> PeriksaAsync(
        byte[] gambar,
        string ekstensi,
        string nim,
        CancellationToken batal);
}

/// <summary>Dilempar saat mesin OCR tidak terpasang atau gagal dijalankan.</summary>
public class PemeriksaKtmTidakTersediaException(string pesan, Exception? sebab = null)
    : Exception(pesan, sebab);

/// <summary>
/// Aturan menilai teks hasil OCR sebuah foto. Dipisah dari mesin OCR-nya supaya bisa diuji
/// tanpa Tesseract terpasang.
/// </summary>
public static class AturanKtm
{
    public const string AlasanBukanKtm =
        "Foto ini tidak terbaca sebagai KTM UPN Veteran Jakarta. Pastikan seluruh kartu "
        + "terlihat jelas, tegak, tidak buram, dan tidak terpotong.";

    public const string AlasanNimTidakCocok =
        "NIM pada foto KTM tidak terbaca atau tidak sama dengan NIM yang kamu isi. "
        + "Periksa NIM-mu dan pastikan angka NIM di kartu terlihat jelas.";

    /// <summary>
    /// Kata yang menandai kartu milik UPNVJ, dicari pada teks huruf saja (tanpa spasi).
    /// Beberapa varian salah baca OCR yang umum ikut dimasukkan.
    /// </summary>
    private static readonly string[] PenandaKampus =
    [
        "VETERAN", "VETERAM", "UETERAN", "VETERRAN",
        "UPNVJ", "UPNVETERAN",
        "PEMBANGUNANNASIONAL",
    ];

    /// <summary>Huruf yang sering terbaca OCR sebagai pengganti angka.</summary>
    private static char? SebagaiAngka(char c) => c switch
    {
        >= '0' and <= '9' => c,
        'O' or 'o' or 'D' or 'Q' => '0',
        'I' or 'l' or '|' or 'i' or '!' => '1',
        'Z' or 'z' => '2',
        'S' or 's' => '5',
        'G' => '6',
        'B' => '8',
        _ => null,
    };

    public static HasilPemeriksaanKtm Nilai(string teksOcr, string nim)
    {
        var huruf = new string([.. teksOcr.ToUpperInvariant().Where(char.IsAsciiLetterUpper)]);
        var adaPenanda = PenandaKampus.Any(huruf.Contains)
                         || KataUtuh(teksOcr.ToUpperInvariant(), "UPN");

        if (!adaPenanda) return new HasilPemeriksaanKtm(false, AlasanBukanKtm);

        return MemuatNim(teksOcr, nim)
            ? HasilPemeriksaanKtm.Ok
            : new HasilPemeriksaanKtm(false, AlasanNimTidakCocok);
    }

    /// <summary>
    /// Benar kalau NIM muncul di teks, toleran terhadap spasi di sela angka, huruf yang
    /// terbaca sebagai angka, dan satu angka yang salah baca.
    /// </summary>
    public static bool MemuatNim(string teksOcr, string nim)
    {
        // Spasi dibuang dulu supaya "2210 511 087" tetap satu deret, lalu setiap karakter yang
        // bukan (calon) angka menjadi pemisah deret.
        var deret = new StringBuilder();
        foreach (var c in teksOcr)
        {
            if (c is ' ' or '\t') continue;
            deret.Append(SebagaiAngka(c) ?? '|');
        }

        foreach (var potongan in deret.ToString().Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (potongan.Length < nim.Length) continue;
            for (var i = 0; i + nim.Length <= potongan.Length; i++)
            {
                var selisih = 0;
                for (var j = 0; j < nim.Length && selisih <= 1; j++)
                {
                    if (potongan[i + j] != nim[j]) selisih++;
                }

                if (selisih <= 1) return true;
            }
        }

        return false;
    }

    private static bool KataUtuh(string teks, string kata)
    {
        var i = teks.IndexOf(kata, StringComparison.Ordinal);
        while (i >= 0)
        {
            var kiriAman = i == 0 || !char.IsAsciiLetter(teks[i - 1]);
            var akhir = i + kata.Length;
            var kananAman = akhir >= teks.Length || !char.IsAsciiLetter(teks[akhir]);
            if (kiriAman && kananAman) return true;
            i = teks.IndexOf(kata, i + 1, StringComparison.Ordinal);
        }

        return false;
    }
}

/// <summary>
/// Pemeriksa KTM yang membaca teks foto dengan Tesseract OCR lewat baris perintah.
/// </summary>
/// <remarks>
/// Lewat baris perintah, bukan pustaka .NET pembungkus, karena pembungkus Tesseract memuat
/// DLL native yang rawan gagal dimuat di runtime .NET terbaru; program <c>tesseract</c>
/// sendiri cukup dipasang sekali (Windows: <c>winget install UB-Mannheim.TesseractOCR</c>,
/// Linux: <c>apt install tesseract-ocr</c>).
///
/// Lokasinya dicari berurutan: konfigurasi <c>Ktm:Tesseract:Jalur</c>, PATH, lalu folder
/// pemasangan bawaan Windows.
/// </remarks>
public class PemeriksaKtmTesseract(IConfiguration konfigurasi, ILogger<PemeriksaKtmTesseract> log)
    : IPemeriksaKtm
{
    private static readonly TimeSpan BatasWaktu = TimeSpan.FromSeconds(30);

    public async Task<HasilPemeriksaanKtm> PeriksaAsync(
        byte[] gambar,
        string ekstensi,
        string nim,
        CancellationToken batal)
    {
        var program = CariProgram()
            ?? throw new PemeriksaKtmTidakTersediaException(
                "Tesseract OCR belum terpasang di server, jadi foto KTM belum bisa diperiksa.");

        var bahasa = konfigurasi["Ktm:Tesseract:Bahasa"] ?? "eng";
        var berkas = Path.Combine(Path.GetTempPath(), $"upnvj-ktm-{Guid.NewGuid():N}{ekstensi}");

        try
        {
            await File.WriteAllBytesAsync(berkas, gambar, batal);

            // Dua cara membaca halaman: psm 11 (teks tersebar, cocok untuk kartu) lebih dulu,
            // psm 6 (satu blok) kalau yang pertama belum cukup. Teks keduanya digabung.
            var teks = await JalankanAsync(program, berkas, bahasa, "11", batal);
            var hasil = AturanKtm.Nilai(teks, nim);
            if (hasil.Lolos) return hasil;

            teks += "\n" + await JalankanAsync(program, berkas, bahasa, "6", batal);
            return AturanKtm.Nilai(teks, nim);
        }
        finally
        {
            try
            {
                File.Delete(berkas);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private async Task<string> JalankanAsync(
        string program,
        string berkas,
        string bahasa,
        string psm,
        CancellationToken batal)
    {
        var info = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add(berkas);
        info.ArgumentList.Add("stdout");
        info.ArgumentList.Add("-l");
        info.ArgumentList.Add(bahasa);
        info.ArgumentList.Add("--psm");
        info.ArgumentList.Add(psm);

        using var proses = new Process { StartInfo = info };
        try
        {
            proses.Start();
        }
        catch (Exception galat)
        {
            throw new PemeriksaKtmTidakTersediaException("Tesseract OCR gagal dijalankan.", galat);
        }

        using var waktuHabis = CancellationTokenSource.CreateLinkedTokenSource(batal);
        waktuHabis.CancelAfter(BatasWaktu);

        var keluaran = proses.StandardOutput.ReadToEndAsync(waktuHabis.Token);
        var galatTeks = proses.StandardError.ReadToEndAsync(waktuHabis.Token);

        try
        {
            await proses.WaitForExitAsync(waktuHabis.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                proses.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            batal.ThrowIfCancellationRequested();
            throw new PemeriksaKtmTidakTersediaException("Pemeriksaan foto KTM terlalu lama.");
        }

        if (proses.ExitCode != 0)
        {
            log.LogWarning(
                "Tesseract keluar dengan kode {Kode}: {Galat}",
                proses.ExitCode,
                await galatTeks);
            throw new PemeriksaKtmTidakTersediaException("Tesseract OCR gagal membaca foto.");
        }

        return await keluaran;
    }

    private string? CariProgram()
    {
        var dariKonfigurasi = konfigurasi["Ktm:Tesseract:Jalur"];
        if (!string.IsNullOrWhiteSpace(dariKonfigurasi) && File.Exists(dariKonfigurasi))
        {
            return dariKonfigurasi;
        }

        var nama = OperatingSystem.IsWindows() ? "tesseract.exe" : "tesseract";
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var calon = Path.Combine(folder.Trim('"'), nama);
            if (File.Exists(calon)) return calon;
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var akar in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                         Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     })
            {
                if (string.IsNullOrEmpty(akar)) continue;
                var calon = Path.Combine(akar, "Tesseract-OCR", nama);
                if (File.Exists(calon)) return calon;
                calon = Path.Combine(akar, "Programs", "Tesseract-OCR", nama);
                if (File.Exists(calon)) return calon;
            }
        }

        return null;
    }
}

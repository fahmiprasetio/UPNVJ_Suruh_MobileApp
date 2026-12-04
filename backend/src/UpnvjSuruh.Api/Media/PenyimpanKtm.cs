using System.Text.RegularExpressions;

namespace UpnvjSuruh.Api.Media;

/// <summary>
/// Menyimpan foto KTM pendaftar di folder privat server.
/// </summary>
/// <remarks>
/// Terpisah dari <see cref="PenyimpanFoto"/> dengan sengaja. Foto bukti dilayani ke pihak
/// order lewat <c>BerkasBuktiController</c>; foto KTM memuat identitas lengkap mahasiswa dan
/// hanya boleh dibaca admin lewat <c>AdminVerifikasiController</c>. Folder yang berbeda
/// berarti tidak ada jalur yang bisa salah melayani yang satu sebagai yang lain, dan
/// penyapu foto bukti tidak pernah menyentuh foto KTM.
///
/// Folder bawaannya ada di bawah <c>berkas/</c> proyek API, yang sudah diabaikan git.
/// </remarks>
public partial class PenyimpanKtm(IWebHostEnvironment lingkungan, IConfiguration konfigurasi)
{
    /// <summary>Batas ukuran satu foto KTM, sama dengan foto bukti.</summary>
    public const long BatasUkuranByte = PenyimpanFoto.BatasUkuranByte;

    private string Akar => konfigurasi["Media:FolderKtm"]
                           ?? Path.Combine(lingkungan.ContentRootPath, "berkas", "ktm");

    /// <summary>Menyimpan satu foto, mengembalikan nama berkas buatan server.</summary>
    public async Task<string> SimpanAsync(byte[] isi, string ekstensi, CancellationToken batal)
    {
        Directory.CreateDirectory(Akar);

        // Nama dibuat server, tidak pernah dari nama berkas kiriman, supaya tidak ada "..\"
        // yang menuntun penulisan keluar dari folder ini.
        var nama = $"{Guid.NewGuid():N}{ekstensi}";
        var jalur = Path.Combine(Akar, nama);

        try
        {
            await File.WriteAllBytesAsync(jalur, isi, batal);
            return nama;
        }
        catch
        {
            try
            {
                File.Delete(jalur);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    /// <summary>
    /// Jalur lengkap berkas, atau <c>null</c> kalau namanya bukan buatan server atau
    /// berkasnya sudah tidak ada.
    /// </summary>
    public string? Jalur(string? nama)
    {
        if (nama is null || !PolaNama().IsMatch(nama)) return null;
        var jalur = Path.Combine(Akar, nama);
        return File.Exists(jalur) ? jalur : null;
    }

    /// <summary>Menghapus berkas, best-effort. Benar kalau berkasnya memang terhapus.</summary>
    public bool Hapus(string? nama)
    {
        var jalur = Jalur(nama);
        if (jalur is null) return false;

        try
        {
            File.Delete(jalur);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string? TipeKonten(string nama) => PenyimpanFoto.TipeKonten(nama);

    [GeneratedRegex("^[0-9a-f]{32}\\.(jpg|png)$")]
    private static partial Regex PolaNama();
}

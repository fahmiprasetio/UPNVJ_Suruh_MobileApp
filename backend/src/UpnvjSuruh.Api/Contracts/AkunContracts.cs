using System.ComponentModel.DataAnnotations;
using UpnvjSuruh.Api.Data;

namespace UpnvjSuruh.Api.Contracts;

/// <summary>
/// Permintaan menghapus akun sendiri, dibuktikan dengan NIM/nomor HP dan password.
/// </summary>
/// <remarks>
/// Identitas dan password, bukan token. Bentuk yang sama dengan <see cref="MasukRequest"/>
/// dipakai dengan sengaja: yang membuktikan seseorang berhak atas akun ini sama dengan saat
/// masuk. Karena tidak butuh token, jalur yang sama bisa dipakai aplikasi (pengguna yang
/// sedang masuk) maupun halaman publik penghapusan akun tanpa membuat dua aturan yang bisa
/// berbeda.
///
/// Tidak ada kolom alasan. Alasan orang pergi bukan data yang dibutuhkan untuk menghapus
/// akunnya.
/// </remarks>
public record HapusAkunRequest
{
    [Required(AllowEmptyStrings = false, ErrorMessage = "Isi NIM atau nomor HP.")]
    [MaxLength(BatasMasukan.NomorHp)]
    public string Identitas { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.Password)]
    public string Password { get; init; } = string.Empty;
}

/// <summary>
/// Jawaban pemeriksaan awal: apakah akun ini boleh dihapus sekarang, dan kalau belum, kenapa.
/// </summary>
/// <param name="BisaDihapus">Benar kalau tidak ada satu pun penghalang.</param>
/// <param name="Penghalang">
/// Kalimat utuh yang siap ditampilkan apa adanya kepada pemiliknya, satu per penghalang.
/// Kosong kalau <paramref name="BisaDihapus"/> benar.
/// </param>
public record PraPenghapusanResponse(bool BisaDihapus, IReadOnlyList<string> Penghalang);

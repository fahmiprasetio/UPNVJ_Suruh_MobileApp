using System.ComponentModel.DataAnnotations;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Contracts;

/// <summary>
/// Permintaan mendaftar sebagai mahasiswa UPNVJ, dikirim sebagai multipart/form-data
/// bersama foto KTM.
///
/// PERHATIKAN APA YANG TIDAK ADA DI SINI: tidak ada field peran, dan itu disengaja. Peran
/// runner dan admin hanya boleh diberikan admin lewat dashboard, tidak pernah atas
/// permintaan sendiri. Runner adalah pegawai mitra yang dipercaya masuk ke kos orang dan
/// memegang uang belanja, dan menjadi runner menuntut wawancara lebih dulu.
///
/// Jangan menambahkan field peran di sini "supaya fleksibel lalu diabaikan saja". Field yang
/// ada tapi diabaikan hari ini akan diam-diam mulai dibaca oleh versi berikutnya. Aturan yang
/// sama ditulis di kontrak <c>AuthRepository</c> sisi mobile.
/// </summary>
public record DaftarRequest
{
    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.Nama)]
    public string Nama { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [Nim]
    public string Nim { get; init; } = string.Empty;

    /// <summary>
    /// Nomor HP untuk dihubungi runner/admin. Hanya disimpan, tidak diverifikasi lewat kode.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.NomorHp)]
    [NomorHp]
    public string NoHp { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MinLength(8, ErrorMessage = "Password minimal 8 karakter.")]
    [MaxLength(BatasMasukan.Password)]
    public string Password { get; init; } = string.Empty;

    [Required(ErrorMessage = "Foto KTM wajib diunggah.")]
    public IFormFile? FotoKtm { get; init; }
}

/// <summary>Jawaban pendaftaran yang diterima dan masuk antrean verifikasi admin.</summary>
/// <param name="Pesan">Kalimat untuk ditampilkan apa adanya ke pendaftar.</param>
/// <param name="BatasVerifikasiPada">Batas waktu janji verifikasi admin (1x24 jam).</param>
public record DaftarResponse(string Pesan, DateTime BatasVerifikasiPada);

/// <summary>Masuk dengan NIM (atau nomor HP untuk akun tanpa NIM) dan password.</summary>
public record MasukRequest
{
    /// <summary>
    /// NIM, atau nomor HP berawalan 08 untuk akun yang tidak punya NIM (admin, runner mitra,
    /// akun lama).
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Isi NIM atau nomor HP.")]
    [MaxLength(BatasMasukan.NomorHp)]
    public string Identitas { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.Password)]
    public string Password { get; init; } = string.Empty;
}

/// <summary>Mengganti password sendiri, dibuktikan dengan password yang sedang berlaku.</summary>
/// <remarks>
/// Menuntut password lama, bukan cuma token yang sedang dipegang: token yang dicuri sesaat
/// berlaku cuma sampai ia kedaluwarsa, sedangkan password yang diganti lewatnya bertahan
/// selamanya. <see cref="PasswordLama"/> boleh kosong hanya untuk akun lama yang memang
/// belum pernah punya password.
/// </remarks>
public record AturPasswordRequest
{
    [MaxLength(BatasMasukan.Password)]
    public string? PasswordLama { get; init; }

    [Required(AllowEmptyStrings = false)]
    [MinLength(8, ErrorMessage = "Password minimal 8 karakter.")]
    [MaxLength(BatasMasukan.Password)]
    public string Password { get; init; } = string.Empty;
}

/// <summary>
/// Menyunting profil sendiri.
///
/// PERHATIKAN APA YANG TIDAK ADA DI SINI, sama seperti <see cref="DaftarRequest"/>: tidak
/// ada field peran, tidak ada NIM, dan tidak ada nomor HP. Peran karena alasan yang sama
/// persis. NIM karena ia identitas yang sudah diverifikasi admin lewat KTM. Nomor HP karena
/// akun tanpa NIM masih masuk dengannya, jadi menggantinya menuntut password lewat
/// <see cref="GantiNomorHpRequest"/> di bawah, bukan lewat satu field di sini.
/// </summary>
public record PerbaruiProfilRequest
{
    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.Nama)]
    public string Nama { get; init; } = string.Empty;

    /// <summary>
    /// Alamat bawaan, boleh dikosongkan. Bukan alamat order: order membawa alamatnya
    /// sendiri, karena satu orang memesan dari tempat yang berbeda-beda. Yang ini cuma
    /// jawaban yang paling sering ia ketik, disimpan supaya tidak diketik ulang.
    /// </summary>
    [MaxLength(BatasMasukan.Alamat)]
    public string? Alamat { get; init; }
}

/// <summary>Mengganti nomor HP sendiri, dibuktikan dengan password.</summary>
/// <remarks>
/// Nomor HP bukan lagi identitas masuk mahasiswa (NIM yang dipakai), cuma nomor untuk
/// dihubungi, jadi tidak ada kode yang dikirim ke nomor barunya. Password tetap diminta
/// supaya token curian tidak cukup untuk mengalihkan nomor kontak akun, dan karena akun
/// tanpa NIM masih masuk dengan nomor HP.
/// </remarks>
public record GantiNomorHpRequest
{
    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.NomorHp)]
    [NomorHp]
    public string NoHpBaru { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MaxLength(BatasMasukan.Password)]
    public string Password { get; init; } = string.Empty;
}

public record UserResponse(
    Guid Id,
    string Nama,
    string NoHp,
    string? Alamat,
    IReadOnlyList<string> Roles,
    /// <summary>
    /// Terisi selama akun ini ditangguhkan. Dipakai dashboard untuk menandai dan
    /// menjelaskan; aplikasi sendiri tidak pernah menerimanya, karena akun yang
    /// ditangguhkan tidak bisa melewati validasi token sama sekali.
    /// </summary>
    DateTime? DitangguhkanPada = null,
    string? AlasanPenangguhan = null,
    /// <summary>
    /// Benar kalau akun ini sudah pernah mengatur password. Bukan passwordnya sendiri --
    /// itu tidak pernah keluar dari server dalam bentuk apa pun -- cuma penanda supaya
    /// aplikasi tahu menawarkan "atur password" atau "ganti password".
    /// </summary>
    bool PunyaPassword = false,
    /// <summary>NIM mahasiswa, atau null untuk akun tanpa NIM.</summary>
    string? Nim = null,
    /// <summary>Tahap verifikasi KTM: Disetujui, Menunggu, atau Ditolak.</summary>
    string StatusVerifikasi = nameof(Domain.StatusVerifikasi.Disetujui))
{
    public static UserResponse Dari(User user) =>
        new(
            user.Id,
            user.Name,
            user.Phone,
            user.Address,
            [.. user.Roles.Select(r => r.ToString())],
            user.SuspendedAt,
            user.SuspendedReason,
            user.PasswordHash is not null,
            user.Nim,
            user.StatusVerifikasi.ToString());
}

public record MasukResponse(string Token, DateTime KedaluwarsaPada, UserResponse User);

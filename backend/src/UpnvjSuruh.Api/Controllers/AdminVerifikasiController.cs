using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using UpnvjSuruh.Api.Auth;
using UpnvjSuruh.Api.Contracts;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;
using UpnvjSuruh.Api.Media;

namespace UpnvjSuruh.Api.Controllers;

/// <summary>
/// Antrean verifikasi KTM pendaftar baru, untuk admin di dashboard web.
/// </summary>
/// <remarks>
/// Admin dijanjikan memutuskan paling lambat 1x24 jam sejak pendaftaran masuk. Antrean
/// diurutkan dari yang paling lama menunggu, dan setiap baris membawa batas waktunya
/// sendiri supaya dashboard bisa menandai yang sudah lewat.
/// </remarks>
[ApiController]
[Route("api/admin/verifikasi")]
[Authorize(Roles = Peran.Admin)]
public class AdminVerifikasiController(
    AppDbContext db,
    PenyimpanKtm penyimpanKtm,
    TimeProvider waktu,
    ILogger<AdminVerifikasiController> log) : ControllerBase
{
    /// <summary>Daftar pendaftar menurut status, bawaannya yang masih menunggu.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<VerifikasiAkunResponse>>> Daftar(
        [FromQuery] StatusVerifikasi status = StatusVerifikasi.Menunggu,
        CancellationToken batal = default)
    {
        var kueri = db.Users.AsNoTracking()
            .Where(u => u.Nim != null && u.DeletedAt == null && u.StatusVerifikasi == status);

        // Yang menunggu: paling lama menunggu di atas. Yang sudah diputuskan: terbaru di atas.
        kueri = status == StatusVerifikasi.Menunggu
            ? kueri.OrderBy(u => u.VerifikasiDiajukanPada)
            : kueri.OrderByDescending(u => u.DiverifikasiPada);

        var baris = await kueri
            .Take(200)
            .Select(u => new
            {
                User = u,
                NamaAdmin = db.Users
                    .Where(a => a.Id == u.DiverifikasiOlehAdminId)
                    .Select(a => a.Name)
                    .FirstOrDefault(),
            })
            .ToListAsync(batal);

        var sekarang = waktu.GetUtcNow().UtcDateTime;
        return Ok(baris.Select(b => VerifikasiAkunResponse.Dari(b.User, b.NamaAdmin, sekarang)).ToList());
    }

    /// <summary>Foto KTM pendaftar. Hanya admin; tidak pernah di-cache peramban.</summary>
    [HttpGet("{id:guid}/ktm")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FotoKtm(Guid id, CancellationToken batal)
    {
        var nama = await db.Users.AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => u.FotoKtm)
            .SingleOrDefaultAsync(batal);

        var jalur = penyimpanKtm.Jalur(nama);
        var tipe = nama is null ? null : PenyimpanKtm.TipeKonten(nama);
        if (jalur is null || tipe is null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(jalur, tipe);
    }

    /// <summary>Menyetujui pendaftar: sejak ini ia bisa masuk sebagai klien.</summary>
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("{id:guid}/setujui")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VerifikasiAkunResponse>> Setujui(Guid id, CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, batal);
        if (user is null) return NotFound();
        if (user.StatusVerifikasi != StatusVerifikasi.Menunggu) return SudahDiputuskan(user);

        var sekarang = waktu.GetUtcNow().UtcDateTime;
        user.StatusVerifikasi = StatusVerifikasi.Disetujui;
        user.DiverifikasiPada = sekarang;
        user.DiverifikasiOlehAdminId = User.Id();
        user.AlasanPenolakan = null;
        await db.SaveChangesAsync(batal);

        log.LogInformation("Akun {UserId} disetujui admin {AdminId}.", user.Id, User.Id());
        return Ok(VerifikasiAkunResponse.Dari(user, User.Identity?.Name, sekarang));
    }

    /// <summary>Menolak pendaftar dengan alasan yang akan ia baca saat mencoba masuk.</summary>
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("{id:guid}/tolak")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VerifikasiAkunResponse>> Tolak(
        Guid id,
        TolakVerifikasiRequest permintaan,
        CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, batal);
        if (user is null) return NotFound();
        if (user.StatusVerifikasi != StatusVerifikasi.Menunggu) return SudahDiputuskan(user);

        var sekarang = waktu.GetUtcNow().UtcDateTime;
        user.StatusVerifikasi = StatusVerifikasi.Ditolak;
        user.DiverifikasiPada = sekarang;
        user.DiverifikasiOlehAdminId = User.Id();
        user.AlasanPenolakan = permintaan.Alasan.Trim();
        await db.SaveChangesAsync(batal);

        log.LogInformation("Akun {UserId} ditolak admin {AdminId}.", user.Id, User.Id());
        return Ok(VerifikasiAkunResponse.Dari(user, User.Identity?.Name, sekarang));
    }

    private ObjectResult SudahDiputuskan(User user) =>
        StatusCode(StatusCodes.Status409Conflict, new ProblemDetails
        {
            Title = "Pendaftaran ini sudah diputuskan",
            Detail = $"Statusnya sekarang {user.StatusVerifikasi}. Muat ulang antreannya.",
            Status = StatusCodes.Status409Conflict,
        });
}

/// <summary>Satu baris antrean verifikasi.</summary>
/// <param name="BatasPada">Batas janji 1x24 jam sejak pendaftaran masuk.</param>
/// <param name="Terlambat">Benar kalau masih menunggu dan batasnya sudah lewat.</param>
public record VerifikasiAkunResponse(
    Guid Id,
    string Nama,
    string Nim,
    string NoHp,
    string Status,
    DateTime DiajukanPada,
    DateTime BatasPada,
    bool Terlambat,
    DateTime? DiverifikasiPada,
    string? NamaAdmin,
    string? AlasanPenolakan)
{
    public static VerifikasiAkunResponse Dari(User user, string? namaAdmin, DateTime sekarang)
    {
        var diajukan = user.VerifikasiDiajukanPada ?? user.CreatedAt;
        var batas = diajukan.Add(AuthController.BatasVerifikasi);
        return new VerifikasiAkunResponse(
            user.Id,
            user.Name,
            user.Nim ?? string.Empty,
            user.Phone,
            user.StatusVerifikasi.ToString(),
            diajukan,
            batas,
            user.StatusVerifikasi == StatusVerifikasi.Menunggu && sekarang > batas,
            user.DiverifikasiPada,
            namaAdmin,
            user.AlasanPenolakan);
    }
}

/// <summary>Alasan menolak pendaftar. Wajib, karena pendaftar membacanya apa adanya.</summary>
public record TolakVerifikasiRequest
{
    [Required(AllowEmptyStrings = false, ErrorMessage = "Tulis alasan penolakannya.")]
    [MinLength(5, ErrorMessage = "Alasan minimal 5 karakter.")]
    [MaxLength(BatasMasukan.Deskripsi)]
    public string Alasan { get; init; } = string.Empty;
}

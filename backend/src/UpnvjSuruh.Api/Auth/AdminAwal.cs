using Microsoft.EntityFrameworkCore;
using UpnvjSuruh.Api.Contracts;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Auth;

/// <summary>
/// Mengangkat admin pertama.
///
/// Peran hanya bisa diberikan admin, yang berarti sistem yang belum punya admin sama sekali
/// tidak punya jalan mengangkat siapa pun. Jalan keluarnya harus ada, dan harus berada di
/// tempat yang lebih sulit dijangkau daripada API: konfigurasi server. Yang bisa mengangkat
/// admin pertama adalah orang yang memegang user-secrets atau environment variable mesinnya,
/// bukan siapa pun yang bisa mengirim permintaan HTTP.
///
/// <see cref="KunciKonfigurasi"/> menunjuk akunnya, dengan nomor HP atau NIM:
///
///   - Kalau akunnya sudah ada (misalnya mahasiswa yang mendaftar lewat KTM), ia disetujui
///     dan diangkat jadi admin.
///   - Kalau belum ada dan yang ditunjuk nomor HP, akunnya dibuat di sini, asalkan
///     <see cref="KunciPassword"/> juga diisi. Pendaftaran lewat aplikasi menuntut NIM dan
///     KTM, yang tidak dimiliki staf pengelola, jadi tanpa ini admin yang bukan mahasiswa
///     tidak punya jalan masuk sama sekali.
///   - Akun lama yang belum punya password (dulu masuk lewat OTP) mendapat
///     <see cref="KunciPassword"/> sebagai passwordnya. Password yang sudah ada tidak pernah
///     ditimpa: konfigurasi yang tertinggal di server tidak boleh diam-diam mengembalikan
///     password yang sudah diganti pemiliknya.
///
/// Jalan ini tidak lebih kuat daripada yang sudah ada: pemegang konfigurasi server memang
/// sudah bisa mengangkat akun mana pun jadi admin.
/// </summary>
public static class AdminAwal
{
    public const string KunciKonfigurasi = "Admin:NomorHpAwal";
    public const string KunciPassword = "Admin:PasswordAwal";

    /// <summary>Nama akun admin yang dibuat dari konfigurasi; bisa diganti lewat profil.</summary>
    public const string NamaBawaan = "Admin";

    public static async Task PastikanAsync(IServiceProvider penyedia, CancellationToken batal = default)
    {
        using var lingkup = penyedia.CreateScope();
        var konfigurasi = lingkup.ServiceProvider.GetRequiredService<IConfiguration>();
        var identitas = konfigurasi[KunciKonfigurasi]?.Trim();
        if (string.IsNullOrEmpty(identitas)) return;

        await PastikanAsync(
            lingkup.ServiceProvider.GetRequiredService<AppDbContext>(),
            lingkup.ServiceProvider.GetRequiredService<PemeriksaPassword>(),
            lingkup.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(AdminAwal)),
            identitas,
            konfigurasi[KunciPassword],
            batal);
    }

    /// <summary>Inti <see cref="PastikanAsync(IServiceProvider, CancellationToken)"/>, terpisah supaya bisa diuji.</summary>
    public static async Task PastikanAsync(
        AppDbContext db,
        PemeriksaPassword pemeriksaPassword,
        ILogger log,
        string identitas,
        string? passwordAwal,
        CancellationToken batal = default)
    {
        identitas = identitas.Trim();
        if (string.IsNullOrEmpty(passwordAwal)) passwordAwal = null;
        if (passwordAwal is not null && passwordAwal.Length < 8)
        {
            // Gagal saat menyala, bukan diam: admin yang tidak bisa masuk karena passwordnya
            // ditolak diam-diam jauh lebih sulit dilacak.
            throw new InvalidOperationException($"{KunciPassword} minimal 8 karakter.");
        }

        // Boleh nomor HP atau NIM: pendaftar lewat KTM bisa langsung ditunjuk dengan NIM-nya.
        var user = await PemeriksaPassword.MenurutIdentitas(db.Users, identitas).SingleOrDefaultAsync(batal);

        if (user is null)
        {
            if (!PemeriksaPassword.AdalahNomorHp(identitas) || passwordAwal is null)
            {
                log.LogWarning(
                    "{Kunci} menunjuk {Identitas}, tapi belum ada akun dengan identitas itu. "
                    + "Daftarkan dulu lewat aplikasi, atau isi {KunciPassword} supaya akun admin "
                    + "dengan nomor HP itu dibuat saat server menyala.",
                    KunciKonfigurasi, identitas, KunciPassword);
                return;
            }

            if (!new NomorHpAttribute().IsValid(identitas))
            {
                throw new InvalidOperationException(
                    $"{KunciKonfigurasi} harus nomor HP berawalan 08 dengan 10 sampai 15 angka.");
            }

            user = new User
            {
                Name = NamaBawaan,
                Phone = identitas,
                Roles = [UserRole.Klien],
            };
            user.PasswordHash = pemeriksaPassword.Hash(user, passwordAwal);
            db.Users.Add(user);
            log.LogWarning("Akun admin {Identitas} dibuat lewat {Kunci}.", identitas, KunciKonfigurasi);
        }
        else if (user.PasswordHash is null && passwordAwal is not null)
        {
            user.PasswordHash = pemeriksaPassword.Hash(user, passwordAwal);
            log.LogWarning("Password akun {Identitas} diatur lewat {Kunci}.", identitas, KunciPassword);
        }

        // Admin pertama tidak punya siapa pun yang bisa menyetujui KTM-nya, jadi ia
        // disetujui di sini juga.
        if (user.StatusVerifikasi != StatusVerifikasi.Disetujui)
        {
            user.StatusVerifikasi = StatusVerifikasi.Disetujui;
            user.DiverifikasiPada = DateTime.UtcNow;
            user.DiverifikasiOlehAdminId = user.Id;
            user.AlasanPenolakan = null;
        }

        if (user.Roles.Contains(UserRole.Admin))
        {
            await db.SaveChangesAsync(batal);
            return;
        }

        var sebelum = user.Roles.Distinct().OrderBy(r => r).ToList();
        user.Roles = [.. sebelum.Append(UserRole.Admin).Distinct().OrderBy(r => r)];

        // Ikut dicatat seperti perubahan peran lainnya, dengan dirinya sendiri sebagai yang
        // mengubah. Perubahan peran yang tidak meninggalkan jejak justru yang paling menarik
        // bagi orang yang memeriksa belakangan.
        db.UserRoleChanges.Add(new UserRoleChange
        {
            UserId = user.Id,
            ChangedByAdminId = user.Id,
            RolesBefore = sebelum,
            RolesAfter = user.Roles,
            Reason = $"Admin pertama, diangkat lewat konfigurasi server ({KunciKonfigurasi}).",
        });

        await db.SaveChangesAsync(batal);
        log.LogWarning("{Identitas} diangkat jadi admin lewat {Kunci}.", identitas, KunciKonfigurasi);
    }
}

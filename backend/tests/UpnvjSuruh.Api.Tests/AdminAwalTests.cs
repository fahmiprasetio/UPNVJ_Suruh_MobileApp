using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UpnvjSuruh.Api.Auth;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Tests;

/// <summary>
/// Admin pertama dari konfigurasi server: mengangkat akun yang sudah ada, atau membuat akun
/// admin bernomor HP kalau passwordnya juga diberikan.
/// </summary>
public class AdminAwalTests(DatabaseApiFactory pabrik) : IClassFixture<DatabaseApiFactory>
{
    private const string PasswordAwal = "passwordAwal123";

    private async Task JalankanAsync(string identitas, string? password)
    {
        using var lingkup = pabrik.Services.CreateScope();
        await AdminAwal.PastikanAsync(
            lingkup.ServiceProvider.GetRequiredService<AppDbContext>(),
            lingkup.ServiceProvider.GetRequiredService<PemeriksaPassword>(),
            NullLogger.Instance,
            identitas,
            password);
    }

    private async Task<User?> CariAsync(string noHp)
    {
        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Phone == noHp);
    }

    private async Task<int> JumlahPerubahanPeranAsync(Guid userId)
    {
        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.UserRoleChanges.CountAsync(c => c.UserId == userId);
    }

    private async Task<User> SimpanAsync(User user)
    {
        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private bool PasswordCocok(User user, string password) =>
        pabrik.Services.GetRequiredService<PemeriksaPassword>().Cocok(user, password);

    [Fact]
    public async Task Nomor_HP_baru_dengan_password_membuat_akun_admin_yang_bisa_masuk()
    {
        var noHp = UjiAkun.NomorBaru();

        await JalankanAsync(noHp, PasswordAwal);

        var user = await CariAsync(noHp);
        Assert.NotNull(user);
        Assert.Equal([UserRole.Klien, UserRole.Admin], user.Roles);
        Assert.Equal(StatusVerifikasi.Disetujui, user.StatusVerifikasi);
        Assert.Null(user.Nim);
        Assert.True(PasswordCocok(user, PasswordAwal));
        Assert.Equal(1, await JumlahPerubahanPeranAsync(user.Id));

        var jawaban = await pabrik.CreateClient().PostAsJsonAsync(
            "/api/auth/masuk", new { Identitas = noHp, Password = PasswordAwal });
        Assert.Equal(HttpStatusCode.OK, jawaban.StatusCode);
    }

    [Fact]
    public async Task Dijalankan_ulang_setiap_server_menyala_tidak_menggandakan_apa_pun()
    {
        var noHp = UjiAkun.NomorBaru();

        await JalankanAsync(noHp, PasswordAwal);
        await JalankanAsync(noHp, PasswordAwal);

        var user = await CariAsync(noHp);
        Assert.NotNull(user);
        Assert.Equal(1, await JumlahPerubahanPeranAsync(user.Id));
    }

    [Fact]
    public async Task Tanpa_password_akun_yang_belum_ada_tidak_dibuat()
    {
        var noHp = UjiAkun.NomorBaru();

        await JalankanAsync(noHp, null);

        Assert.Null(await CariAsync(noHp));
    }

    [Fact]
    public async Task NIM_yang_belum_terdaftar_tidak_pernah_membuat_akun()
    {
        await JalankanAsync("2210511999", PasswordAwal);

        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(u => u.Nim == "2210511999"));
    }

    [Fact]
    public async Task Password_akun_yang_sudah_ada_tidak_ditimpa()
    {
        var noHp = UjiAkun.NomorBaru();
        var pemeriksa = pabrik.Services.GetRequiredService<PemeriksaPassword>();
        var lama = new User { Name = "Pemilik Lama", Phone = noHp };
        lama.PasswordHash = pemeriksa.Hash(lama, "passwordPemilik1");
        await SimpanAsync(lama);

        await JalankanAsync(noHp, PasswordAwal);

        var user = await CariAsync(noHp);
        Assert.NotNull(user);
        Assert.Contains(UserRole.Admin, user.Roles);
        Assert.True(PasswordCocok(user, "passwordPemilik1"));
        Assert.False(PasswordCocok(user, PasswordAwal));
    }

    [Fact]
    public async Task Akun_lama_tanpa_password_mendapat_password_dari_konfigurasi()
    {
        var noHp = UjiAkun.NomorBaru();
        await SimpanAsync(new User { Name = "Admin Era OTP", Phone = noHp, Roles = [UserRole.Admin] });

        await JalankanAsync(noHp, PasswordAwal);

        var user = await CariAsync(noHp);
        Assert.NotNull(user);
        Assert.True(PasswordCocok(user, PasswordAwal));
    }

    [Fact]
    public async Task Password_terlalu_pendek_menghentikan_server()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => JalankanAsync(UjiAkun.NomorBaru(), "pendek"));
    }

    [Fact]
    public async Task Nomor_HP_yang_bentuknya_salah_menghentikan_server()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => JalankanAsync("0123", PasswordAwal));
    }
}

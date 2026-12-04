using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UpnvjSuruh.Api.Auth;
using UpnvjSuruh.Api.Controllers;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Tests;

/// <summary>Antrean verifikasi KTM di dashboard admin.</summary>
public class AdminVerifikasiTests(DatabaseApiFactory pabrik) : IClassFixture<DatabaseApiFactory>
{
    private async Task<HttpClient> KlienBertokenAsync(params UserRole[] peran)
    {
        var user = new User
        {
            Name = "Admin " + Guid.NewGuid().ToString("N")[..6],
            Phone = UjiAkun.NomorBaru(),
            PasswordHash = UjiAkun.Hash(),
            Roles = [.. peran],
        };

        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var (token, _) = new TokenService(Microsoft.Extensions.Options.Options.Create(new JwtOptions
        {
            Issuer = ApiFactory.Issuer,
            Audience = ApiFactory.Audience,
            SigningKey = ApiFactory.SigningKey,
            MasaBerlakuMenit = 60,
        })).Terbitkan(user);

        var klien = pabrik.CreateClient();
        klien.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return klien;
    }

    private async Task<(Guid Id, string Nim)> PendaftarAsync()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(pabrik.CreateClient(), nim, UjiAkun.NomorBaru(), "Pendaftar Uji"))
            .EnsureSuccessStatusCode();

        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await db.Users.Where(u => u.Nim == nim).Select(u => u.Id).SingleAsync();
        return (id, nim);
    }

    private Task<HttpResponseMessage> MasukAsync(string nim) =>
        pabrik.CreateClient().PostAsJsonAsync(
            "/api/auth/masuk", new { Identitas = nim, Password = UjiAkun.PasswordUji });

    [Fact]
    public async Task PendaftarBaruMunculDiAntreanDenganBatas24Jam()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, nim) = await PendaftarAsync();

        var antrean = await admin.GetFromJsonAsync<List<VerifikasiAkunResponse>>("/api/admin/verifikasi");

        var baris = Assert.Single(antrean!, b => b.Id == id);
        Assert.Equal(nim, baris.Nim);
        Assert.Equal("Menunggu", baris.Status);
        Assert.Equal(TimeSpan.FromHours(24), baris.BatasPada - baris.DiajukanPada);
        Assert.False(baris.Terlambat);
    }

    [Fact]
    public async Task AdminBisaMelihatFotoKtmPendaftar()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, _) = await PendaftarAsync();

        var jawaban = await admin.GetAsync($"/api/admin/verifikasi/{id}/ktm");

        jawaban.EnsureSuccessStatusCode();
        Assert.Equal("image/png", jawaban.Content.Headers.ContentType?.MediaType);
        Assert.Equal(UjiAkun.FotoKtmUji, await jawaban.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task BukanAdminTidakBisaMelihatAntreanMaupunFotoKtm()
    {
        var runner = await KlienBertokenAsync(UserRole.Klien, UserRole.Runner);
        var (id, _) = await PendaftarAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await runner.GetAsync("/api/admin/verifikasi")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await runner.GetAsync($"/api/admin/verifikasi/{id}/ktm")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await pabrik.CreateClient().GetAsync($"/api/admin/verifikasi/{id}/ktm")).StatusCode);
    }

    [Fact]
    public async Task DisetujuiAdminLaluBisaMasuk()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, nim) = await PendaftarAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await MasukAsync(nim)).StatusCode);

        var jawaban = await admin.PostAsync($"/api/admin/verifikasi/{id}/setujui", null);

        jawaban.EnsureSuccessStatusCode();
        var isi = (await jawaban.Content.ReadFromJsonAsync<VerifikasiAkunResponse>())!;
        Assert.Equal("Disetujui", isi.Status);
        Assert.NotNull(isi.NamaAdmin);
        (await MasukAsync(nim)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task DitolakAdminDenganAlasanYangTerbacaSaatMasuk()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, nim) = await PendaftarAsync();

        (await admin.PostAsJsonAsync(
            $"/api/admin/verifikasi/{id}/tolak", new { Alasan = "Foto KTM terpotong." }))
            .EnsureSuccessStatusCode();

        var masuk = await MasukAsync(nim);
        Assert.Equal(HttpStatusCode.Forbidden, masuk.StatusCode);
        Assert.Contains("Foto KTM terpotong.", await masuk.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task MenolakTanpaAlasanDitolak()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, _) = await PendaftarAsync();

        var jawaban = await admin.PostAsJsonAsync($"/api/admin/verifikasi/{id}/tolak", new { Alasan = " " });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task YangSudahDiputuskanTidakBisaDiputuskanLagi()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, _) = await PendaftarAsync();
        (await admin.PostAsync($"/api/admin/verifikasi/{id}/setujui", null)).EnsureSuccessStatusCode();

        var jawaban = await admin.PostAsJsonAsync(
            $"/api/admin/verifikasi/{id}/tolak", new { Alasan = "Berubah pikiran." });

        Assert.Equal(HttpStatusCode.Conflict, jawaban.StatusCode);
    }

    [Fact]
    public async Task YangLewat24JamDitandaiTerlambat()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);
        var (id, _) = await PendaftarAsync();
        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == id);
            user.VerifikasiDiajukanPada = DateTime.UtcNow.AddHours(-25);
            await db.SaveChangesAsync();
        }

        var antrean = await admin.GetFromJsonAsync<List<VerifikasiAkunResponse>>("/api/admin/verifikasi");

        Assert.True(Assert.Single(antrean!, b => b.Id == id).Terlambat);
    }

    [Fact]
    public async Task AkunLamaTanpaNimTidakMasukAntrean()
    {
        var admin = await KlienBertokenAsync(UserRole.Admin);

        var disetujui = await admin.GetFromJsonAsync<List<VerifikasiAkunResponse>>(
            "/api/admin/verifikasi?status=Disetujui");

        Assert.All(disetujui!, b => Assert.False(string.IsNullOrEmpty(b.Nim)));
    }
}

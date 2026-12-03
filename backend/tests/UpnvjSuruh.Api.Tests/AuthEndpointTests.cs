using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UpnvjSuruh.Api.Contracts;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;
using UpnvjSuruh.Api.Media;

namespace UpnvjSuruh.Api.Tests;

/// <summary>
/// Pendaftaran NIM + KTM, masuk NIM/nomor HP + password, dan profil sendiri.
/// </summary>
public class AuthEndpointTests(DatabaseApiFactory pabrik) : IClassFixture<DatabaseApiFactory>, IDisposable
{
    private HttpClient Klien() => pabrik.CreateClient();

    private static string Panjang(int n) => new('a', n);

    public void Dispose() => pabrik.Ktm.Pulihkan();

    private async Task<User> BacaUserNimAsync(string nim)
    {
        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Nim == nim);
    }

    private async Task SetujuiLangsungAsync(string nim)
    {
        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Nim == nim);
        user.StatusVerifikasi = StatusVerifikasi.Disetujui;
        user.DiverifikasiPada = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> MasukAsync(
        HttpClient klien, string identitas, string password = UjiAkun.PasswordUji) =>
        klien.PostAsJsonAsync("/api/auth/masuk", new { Identitas = identitas, Password = password });

    private async Task<(string Nim, string NoHp)> DaftarDanSetujuiAsync(string nama = "Dina Rahmawati")
    {
        var nim = UjiAkun.NimBaru();
        var noHp = UjiAkun.NomorBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, noHp, nama)).EnsureSuccessStatusCode();
        await SetujuiLangsungAsync(nim);
        return (nim, noHp);
    }

    private async Task<HttpClient> KlienMasukAsync(string nama = "Dina Rahmawati")
    {
        var (nim, _) = await DaftarDanSetujuiAsync(nama);
        var klien = Klien();
        var masuk = await MasukAsync(klien, nim);
        masuk.EnsureSuccessStatusCode();
        var isi = (await masuk.Content.ReadFromJsonAsync<MasukResponse>())!;
        klien.DefaultRequestHeaders.Authorization = new("Bearer", isi.Token);
        return klien;
    }

    // --- Pendaftaran ---

    [Fact]
    public async Task PendaftaranYangLolosMasukAntreanMenungguSebagaiKlien()
    {
        var nim = UjiAkun.NimBaru();
        var noHp = UjiAkun.NomorBaru();

        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, noHp, "Dina Rahmawati");

        Assert.Equal(HttpStatusCode.Created, jawaban.StatusCode);
        var isi = (await jawaban.Content.ReadFromJsonAsync<DaftarResponse>())!;
        Assert.Contains("1x24 jam", isi.Pesan);

        var user = await BacaUserNimAsync(nim);
        Assert.Equal(StatusVerifikasi.Menunggu, user.StatusVerifikasi);
        Assert.Equal(noHp, user.Phone);
        Assert.Equal([UserRole.Klien], user.Roles);
        Assert.NotNull(user.FotoKtm);
        Assert.NotNull(user.VerifikasiDiajukanPada);
        Assert.Equal(nim, pabrik.Ktm.NimTerakhir);
    }

    [Fact]
    public async Task PendaftaranMenyimpanSidikBukanPasswordTeksPolos()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru())).EnsureSuccessStatusCode();

        var user = await BacaUserNimAsync(nim);
        Assert.NotNull(user.PasswordHash);
        Assert.DoesNotContain(UjiAkun.PasswordUji, user.PasswordHash);
    }

    [Fact]
    public async Task MemintaPeranRunnerSaatMendaftarTidakBerpengaruh()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(
            Klien(), nim, UjiAkun.NomorBaru(),
            tambahan: new Dictionary<string, string> { ["Roles"] = "Runner", ["StatusVerifikasi"] = "Disetujui" }))
            .EnsureSuccessStatusCode();

        var user = await BacaUserNimAsync(nim);
        Assert.Equal([UserRole.Klien], user.Roles);
        Assert.Equal(StatusVerifikasi.Menunggu, user.StatusVerifikasi);
    }

    [Fact]
    public async Task FotoYangBukanKtmDitolakDanTidakMasukAntrean()
    {
        pabrik.Ktm.Hasil = new HasilPemeriksaanKtm(false, AturanKtm.AlasanBukanKtm);
        var nim = UjiAkun.NimBaru();

        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, jawaban.StatusCode);
        Assert.Contains("tidak terbaca sebagai KTM", await jawaban.Content.ReadAsStringAsync());

        using var lingkup = pabrik.Services.CreateScope();
        var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(u => u.Nim == nim));
    }

    [Fact]
    public async Task BerkasYangBukanGambarDitolakSebelumOcr()
    {
        pabrik.Ktm.Tersedia = false; // kalau OCR sampai dipanggil, jawabannya 503, bukan 400

        var jawaban = await UjiAkun.DaftarAsync(
            Klien(), UjiAkun.NimBaru(), UjiAkun.NomorBaru(), foto: "bukan gambar"u8.ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task TanpaFotoKtmDitolak()
    {
        var isi = new MultipartFormDataContent
        {
            { new StringContent("Dina"), "Nama" },
            { new StringContent(UjiAkun.NimBaru()), "Nim" },
            { new StringContent(UjiAkun.NomorBaru()), "NoHp" },
            { new StringContent(UjiAkun.PasswordUji), "Password" },
        };

        var jawaban = await Klien().PostAsync("/api/auth/daftar", isi);

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task OcrYangMatiDijawab503DenganPesanJelas()
    {
        pabrik.Ktm.Tersedia = false;

        var jawaban = await UjiAkun.DaftarAsync(Klien(), UjiAkun.NimBaru(), UjiAkun.NomorBaru());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, jawaban.StatusCode);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("0210511087")]
    [InlineData("22105110870")]
    [InlineData("22105x1087")]
    public async Task NimYangBentuknyaSalahDitolak(string nim)
    {
        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru());

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("6281234567890")]
    [InlineData("08abc1234567")]
    public async Task NomorYangBentuknyaSalahDitolak(string noHp)
    {
        var jawaban = await UjiAkun.DaftarAsync(Klien(), UjiAkun.NimBaru(), noHp);

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task NimYangSedangMenungguTidakBisaDidaftarkanLagi()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru())).EnsureSuccessStatusCode();

        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru());

        Assert.Equal(HttpStatusCode.Conflict, jawaban.StatusCode);
        Assert.Contains("menunggu verifikasi", await jawaban.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NimYangSudahDisetujuiTidakBisaDidaftarkanLagi()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();

        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru(), "Penyusup");

        Assert.Equal(HttpStatusCode.Conflict, jawaban.StatusCode);
        Assert.Equal("Dina Rahmawati", (await BacaUserNimAsync(nim)).Name);
    }

    [Fact]
    public async Task NomorHpYangDipakaiAkunLainDitolak()
    {
        var (_, noHp) = await DaftarDanSetujuiAsync();

        var jawaban = await UjiAkun.DaftarAsync(Klien(), UjiAkun.NimBaru(), noHp);

        Assert.Equal(HttpStatusCode.Conflict, jawaban.StatusCode);
    }

    [Fact]
    public async Task NimYangDitolakBolehMendaftarUlangDanKembaliKeAntrean()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru(), "Nama Lama")).EnsureSuccessStatusCode();
        var pertama = await BacaUserNimAsync(nim);

        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Nim == nim);
            user.StatusVerifikasi = StatusVerifikasi.Ditolak;
            user.AlasanPenolakan = "Foto buram.";
            await db.SaveChangesAsync();
        }

        var noHpBaru = UjiAkun.NomorBaru();
        var jawaban = await UjiAkun.DaftarAsync(Klien(), nim, noHpBaru, "Nama Baru", "passwordBaru99");

        Assert.Equal(HttpStatusCode.Created, jawaban.StatusCode);
        var kedua = await BacaUserNimAsync(nim);
        Assert.Equal(pertama.Id, kedua.Id);
        Assert.Equal("Nama Baru", kedua.Name);
        Assert.Equal(noHpBaru, kedua.Phone);
        Assert.Equal(StatusVerifikasi.Menunggu, kedua.StatusVerifikasi);
        Assert.Null(kedua.AlasanPenolakan);
        Assert.NotEqual(pertama.FotoKtm, kedua.FotoKtm);
    }

    // --- Masuk ---

    [Fact]
    public async Task AkunYangMenungguVerifikasiBelumBisaMasuk()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru())).EnsureSuccessStatusCode();

        var jawaban = await MasukAsync(Klien(), nim);

        Assert.Equal(HttpStatusCode.Forbidden, jawaban.StatusCode);
        using var json = JsonDocument.Parse(await jawaban.Content.ReadAsStringAsync());
        Assert.Equal("Menunggu", json.RootElement.GetProperty("statusVerifikasi").GetString());
        Assert.Contains("1x24 jam", json.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AkunYangDitolakMelihatAlasannyaSaatMasuk()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru())).EnsureSuccessStatusCode();
        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Nim == nim);
            user.StatusVerifikasi = StatusVerifikasi.Ditolak;
            user.AlasanPenolakan = "NIM di KTM tidak terbaca";
            await db.SaveChangesAsync();
        }

        var jawaban = await MasukAsync(Klien(), nim);

        Assert.Equal(HttpStatusCode.Forbidden, jawaban.StatusCode);
        var isi = await jawaban.Content.ReadAsStringAsync();
        Assert.Contains("NIM di KTM tidak terbaca", isi);
        Assert.Contains("Ditolak", isi);
    }

    [Fact]
    public async Task StatusVerifikasiTidakDisebutKalauPasswordSalah()
    {
        var nim = UjiAkun.NimBaru();
        (await UjiAkun.DaftarAsync(Klien(), nim, UjiAkun.NomorBaru())).EnsureSuccessStatusCode();

        var jawaban = await MasukAsync(Klien(), nim, "passwordSalah1");

        Assert.Equal(HttpStatusCode.Unauthorized, jawaban.StatusCode);
        Assert.DoesNotContain("Menunggu", await jawaban.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SetelahDisetujuiBisaMasukDenganNimDanPassword()
    {
        var (nim, noHp) = await DaftarDanSetujuiAsync();

        var jawaban = await MasukAsync(Klien(), nim);

        jawaban.EnsureSuccessStatusCode();
        var isi = (await jawaban.Content.ReadFromJsonAsync<MasukResponse>())!;
        Assert.False(string.IsNullOrEmpty(isi.Token));
        Assert.Equal(nim, isi.User.Nim);
        Assert.Equal(noHp, isi.User.NoHp);
        Assert.Equal(["Klien"], isi.User.Roles);
    }

    [Fact]
    public async Task AkunTanpaNimMasukDenganNomorHp()
    {
        var noHp = UjiAkun.NomorBaru();
        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new User
            {
                Name = "Runner Mitra",
                Phone = noHp,
                PasswordHash = UjiAkun.Hash(),
                Roles = [UserRole.Klien, UserRole.Runner],
            });
            await db.SaveChangesAsync();
        }

        var jawaban = await MasukAsync(Klien(), noHp);

        jawaban.EnsureSuccessStatusCode();
        var isi = (await jawaban.Content.ReadFromJsonAsync<MasukResponse>())!;
        Assert.Contains("Runner", isi.User.Roles);
    }

    [Fact]
    public async Task IdentitasTidakTerdaftarDanPasswordSalahDijawabSama()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();

        var salahPassword = await MasukAsync(Klien(), nim, "bukanPassword1");
        var tidakAda = await MasukAsync(Klien(), UjiAkun.NimBaru());

        Assert.Equal(HttpStatusCode.Unauthorized, salahPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, tidakAda.StatusCode);
        Assert.Equal(
            await salahPassword.Content.ReadAsStringAsync(),
            await tidakAda.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TebakanPasswordBeruntunDikunciSementara()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = Klien();

        for (var i = 0; i < Auth.BatasLaju.GagalMasukPerAkun; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await MasukAsync(klien, nim, "salah" + i + "xyz")).StatusCode);
        }

        // Password benar pun ditahan selama terkunci.
        var jawaban = await MasukAsync(klien, nim);
        Assert.Equal(HttpStatusCode.TooManyRequests, jawaban.StatusCode);
        Assert.True(jawaban.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task MasukBerhasilMenghapusHitunganSalah()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = Klien();

        for (var i = 0; i < Auth.BatasLaju.GagalMasukPerAkun - 1; i++)
        {
            await MasukAsync(klien, nim, "salah" + i + "xyz");
        }

        (await MasukAsync(klien, nim)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await MasukAsync(klien, nim, "salahLagi1")).StatusCode);
        (await MasukAsync(klien, nim)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task EndpointOtpLamaSudahTidakAda()
    {
        var klien = Klien();
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await klien.PostAsJsonAsync("/api/auth/minta-kode", new { NoHp = "081234567890" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await klien.PostAsJsonAsync("/api/auth/masuk-password", new { NoHp = "081234567890", Password = "x" })).StatusCode);
    }

    [Fact]
    public async Task TokenHasilMasukDiterimaHub()
    {
        var klien = await KlienMasukAsync();

        var jawaban = await klien.PostAsync("/hubs/orders/negotiate?negotiateVersion=1", null);

        Assert.Equal(HttpStatusCode.OK, jawaban.StatusCode);
    }

    // --- Password dan nomor HP sendiri ---

    [Fact]
    public async Task PasswordBisaDigantiDenganPasswordLama()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);

        var jawaban = await klien.PostAsJsonAsync(
            "/api/auth/saya/password",
            new { PasswordLama = UjiAkun.PasswordUji, Password = "passwordBaru123" });

        jawaban.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await MasukAsync(Klien(), nim)).StatusCode);
        (await MasukAsync(Klien(), nim, "passwordBaru123")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task PasswordLamaSalahDitolak400DanSesiTetapBerlaku()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);

        var jawaban = await klien.PostAsJsonAsync(
            "/api/auth/saya/password",
            new { PasswordLama = "bukanPassword1", Password = "passwordBaru123" });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await klien.GetAsync("/api/auth/saya")).StatusCode);
    }

    [Fact]
    public async Task NomorHpBisaDigantiDenganPassword()
    {
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);
        var baru = UjiAkun.NomorBaru();

        var jawaban = await klien.PostAsJsonAsync(
            "/api/auth/saya/nomor-hp", new { NoHpBaru = baru, Password = UjiAkun.PasswordUji });

        jawaban.EnsureSuccessStatusCode();
        Assert.Equal(baru, (await BacaUserNimAsync(nim)).Phone);
    }

    [Fact]
    public async Task GantiNomorHpDenganPasswordSalahDitolak()
    {
        var (nim, noHp) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);

        var jawaban = await klien.PostAsJsonAsync(
            "/api/auth/saya/nomor-hp", new { NoHpBaru = UjiAkun.NomorBaru(), Password = "salahSekali1" });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
        Assert.Equal(noHp, (await BacaUserNimAsync(nim)).Phone);
    }

    [Fact]
    public async Task GantiKeNomorYangDipakaiAkunLainDitolak()
    {
        var (_, noHpLain) = await DaftarDanSetujuiAsync();
        var (nim, _) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);

        var jawaban = await klien.PostAsJsonAsync(
            "/api/auth/saya/nomor-hp", new { NoHpBaru = noHpLain, Password = UjiAkun.PasswordUji });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    private async Task<HttpClient> MasukSebagaiAsync(string identitas)
    {
        var klien = Klien();
        var masuk = await MasukAsync(klien, identitas);
        masuk.EnsureSuccessStatusCode();
        var isi = (await masuk.Content.ReadFromJsonAsync<MasukResponse>())!;
        klien.DefaultRequestHeaders.Authorization = new("Bearer", isi.Token);
        return klien;
    }

    // --- Menyunting profil sendiri ---

    [Fact]
    public async Task ProfilSendiriBisaDisuntingNamaDanAlamatnya()
    {
        var klien = await KlienMasukAsync("Dina Rahmwati");

        var jawaban = await klien.PutAsJsonAsync(
            "/api/auth/saya",
            new { Nama = "Dina Rahmawati", Alamat = "Kos Melati kamar 7, Jl. Pondok Labu Raya" });

        jawaban.EnsureSuccessStatusCode();
        var dibaca = await klien.GetFromJsonAsync<UserResponse>("/api/auth/saya");
        Assert.Equal("Dina Rahmawati", dibaca!.Nama);
        Assert.Equal("Kos Melati kamar 7, Jl. Pondok Labu Raya", dibaca.Alamat);
    }

    [Fact]
    public async Task AlamatKosongDisimpanSebagaiNull()
    {
        var klien = await KlienMasukAsync();
        (await klien.PutAsJsonAsync("/api/auth/saya", new { Nama = "Dina", Alamat = "Kos Melati" }))
            .EnsureSuccessStatusCode();

        (await klien.PutAsJsonAsync("/api/auth/saya", new { Nama = "Dina", Alamat = "   " }))
            .EnsureSuccessStatusCode();

        var dibaca = await klien.GetFromJsonAsync<UserResponse>("/api/auth/saya");
        Assert.Null(dibaca!.Alamat);
    }

    [Fact]
    public async Task NamaKosongDitolak()
    {
        var klien = await KlienMasukAsync();

        var jawaban = await klien.PutAsJsonAsync("/api/auth/saya", new { Nama = "   ", Alamat = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task NamaTerlaluPanjangDitolak()
    {
        var klien = await KlienMasukAsync();

        var jawaban = await klien.PutAsJsonAsync(
            "/api/auth/saya",
            new { Nama = Panjang(BatasMasukan.Nama + 1), Alamat = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task AlamatTerlaluPanjangDitolak()
    {
        var klien = await KlienMasukAsync();

        var jawaban = await klien.PutAsJsonAsync(
            "/api/auth/saya",
            new { Nama = "Dina", Alamat = Panjang(BatasMasukan.Alamat + 1) });

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task PeranNimDanNomorHpTidakBisaDiubahLewatProfil()
    {
        var (nim, noHp) = await DaftarDanSetujuiAsync();
        var klien = await MasukSebagaiAsync(nim);

        var jawaban = await klien.PutAsJsonAsync("/api/auth/saya", new
        {
            Nama = "Dina",
            Alamat = (string?)null,
            Roles = new[] { "Admin" },
            NoHp = "081100000000",
            Nim = "2399999999",
        });

        jawaban.EnsureSuccessStatusCode();
        var sesudah = (await jawaban.Content.ReadFromJsonAsync<UserResponse>())!;
        Assert.Equal(noHp, sesudah.NoHp);
        Assert.Equal(nim, sesudah.Nim);
        Assert.Equal(["Klien"], sesudah.Roles);
    }

    [Fact]
    public async Task ProfilTidakBisaDisuntingTanpaToken()
    {
        var jawaban = await Klien().PutAsJsonAsync(
            "/api/auth/saya",
            new { Nama = "Siapa Saja", Alamat = (string?)null });

        Assert.Equal(HttpStatusCode.Unauthorized, jawaban.StatusCode);
    }
}

using System.Globalization;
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
/// Pendaftaran mahasiswa lewat NIM + foto KTM, dan masuk dengan NIM (atau nomor HP untuk akun
/// tanpa NIM) + password. Tidak ada kode OTP di mana pun.
/// </summary>
/// <remarks>
/// Alurnya:
/// <list type="number">
/// <item>Mahasiswa mendaftar dengan nama, NIM, nomor HP, password, dan foto KTM.</item>
/// <item>Foto KTM diperiksa otomatis (<see cref="IPemeriksaKtm"/>). Yang jelas bukan KTM
/// UPNVJ ditolak saat itu juga dan tidak pernah masuk antrean.</item>
/// <item>Yang lolos masuk antrean admin berstatus <see cref="StatusVerifikasi.Menunggu"/>.
/// Admin menyetujui atau menolak manual lewat dashboard web, dijanjikan paling lambat 1x24
/// jam.</item>
/// <item>Setelah disetujui, mahasiswa masuk dengan NIM dan password yang ia buat, sebagai
/// klien. Menjadi runner tetap lewat wawancara dan diangkat admin.</item>
/// </list>
/// </remarks>
[ApiController]
[Route("api/auth")]
public class AuthController(
    AppDbContext db,
    TokenService token,
    PemeriksaPassword pemeriksaPassword,
    PembatasMasuk pembatasMasuk,
    IPemeriksaKtm pemeriksaKtm,
    PenyimpanKtm penyimpanKtm,
    TimeProvider waktu,
    ILogger<AuthController> log) : ControllerBase
{
    /// <summary>Janji waktu verifikasi admin.</summary>
    public static readonly TimeSpan BatasVerifikasi = TimeSpan.FromHours(24);

    private const string IdentitasAtauPasswordSalah = "NIM/nomor HP atau password salah";

    /// <summary>
    /// Mendaftarkan mahasiswa baru. Selalu lahir sebagai klien yang menunggu verifikasi.
    /// </summary>
    /// <remarks>
    /// Berbeda dari pendaftaran lama berbasis OTP, jawaban di sini TIDAK disamarkan: NIM yang
    /// sudah terdaftar dijawab 409 apa adanya. Penyamaran dulu ada karena nomor HP adalah
    /// rahasia kecil yang bisa dipakai menebak siapa pelanggan; NIM tertera di KTM dan daftar
    /// kelas, dan pendaftar yang sah perlu tahu kenapa ia tidak bisa mendaftar.
    ///
    /// NIM yang pendaftarannya DITOLAK boleh didaftarkan ulang: data lamanya ditimpa dan ia
    /// kembali ke antrean. Akun yang ditolak tidak pernah bisa masuk, jadi tidak ada yang
    /// diambil alih dengan menimpanya.
    /// </remarks>
    [EnableRateLimiting(BatasLaju.KebijakanTamu)]
    [HttpPost("daftar")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(PenyimpanKtm.BatasUkuranByte + 64 * 1024)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DaftarResponse>> Daftar(
        [FromForm] DaftarRequest permintaan,
        CancellationToken batal)
    {
        var nama = permintaan.Nama.Trim();
        var nim = permintaan.Nim.Trim();
        var noHp = permintaan.NoHp.Trim();
        var berkas = permintaan.FotoKtm!;

        // --- Foto: harus gambar JPEG/PNG utuh ---

        if (berkas.Length == 0)
        {
            return Masalah(StatusCodes.Status400BadRequest, "Foto KTM kosong", "Pilih ulang foto KTM-mu.");
        }

        if (berkas.Length > PenyimpanKtm.BatasUkuranByte)
        {
            return Masalah(StatusCodes.Status400BadRequest, "Foto KTM terlalu besar", "Ukuran maksimal 8 MB.");
        }

        byte[] byteMentah;
        await using (var isi = berkas.OpenReadStream())
        {
            using var mentah = new MemoryStream();
            await isi.CopyToAsync(mentah, batal);
            byteMentah = mentah.ToArray();
        }

        using var periksaJenis = new MemoryStream(byteMentah);
        var ekstensi = await JenisGambar.EkstensiAsync(periksaJenis, batal);
        var sah = ekstensi switch
        {
            ".jpg" => ValidasiGambar.SahJpeg(byteMentah),
            ".png" => ValidasiGambar.SahPng(byteMentah),
            _ => false,
        };
        if (ekstensi is null || !sah)
        {
            return Masalah(
                StatusCodes.Status400BadRequest,
                "Berkasnya bukan foto",
                "Unggah foto KTM berformat JPG atau PNG.");
        }

        // --- Bentrok dengan akun lain: dicek sebelum OCR yang mahal ---

        var sudahAda = await db.Users.SingleOrDefaultAsync(u => u.Nim == nim, batal);
        if (sudahAda is not null && sudahAda.StatusVerifikasi != StatusVerifikasi.Ditolak)
        {
            return sudahAda.StatusVerifikasi == StatusVerifikasi.Menunggu
                ? Masalah(
                    StatusCodes.Status409Conflict,
                    "NIM ini sedang menunggu verifikasi",
                    "Pendaftaran dengan NIM ini sudah masuk dan sedang diperiksa admin (maks 1x24 jam).")
                : Masalah(
                    StatusCodes.Status409Conflict,
                    "NIM ini sudah terdaftar",
                    "NIM ini sudah terdaftar. Silakan masuk dengan NIM dan password-mu.");
        }

        if (await db.Users.AnyAsync(u => u.Phone == noHp && (sudahAda == null || u.Id != sudahAda.Id), batal))
        {
            return Masalah(
                StatusCodes.Status409Conflict,
                "Nomor HP sudah dipakai akun lain",
                "Nomor HP ini sudah dipakai akun lain. Gunakan nomor HP lain yang aktif.");
        }

        // --- Pemeriksaan otomatis: benar KTM UPNVJ dengan NIM yang sama? ---

        HasilPemeriksaanKtm hasil;
        try
        {
            hasil = await pemeriksaKtm.PeriksaAsync(byteMentah, ekstensi, nim, batal);
        }
        catch (PemeriksaKtmTidakTersediaException galat)
        {
            log.LogError(galat, "Pemeriksa KTM tidak tersedia.");
            return Masalah(
                StatusCodes.Status503ServiceUnavailable,
                "Pemeriksaan KTM sedang tidak tersedia",
                "Server belum bisa memeriksa foto KTM sekarang. Coba lagi beberapa saat lagi.");
        }

        if (!hasil.Lolos)
        {
            return Masalah(StatusCodes.Status422UnprocessableEntity, "Foto KTM tidak valid", hasil.Alasan);
        }

        // --- Lolos: simpan foto (tanpa Exif) dan masukkan ke antrean admin ---

        var byteSimpan = ekstensi == ".jpg" ? PembersihExif.Buang(byteMentah) : byteMentah;
        var namaFoto = await penyimpanKtm.SimpanAsync(byteSimpan, ekstensi, batal);
        var fotoLama = sudahAda?.FotoKtm;
        var sekarang = waktu.GetUtcNow().UtcDateTime;

        var user = sudahAda ?? new User
        {
            Name = nama,
            Phone = noHp,
            // Ditulis di sini, tidak pernah diambil dari permintaan.
            Roles = [UserRole.Klien],
        };
        user.Name = nama;
        user.Phone = noHp;
        user.Nim = nim;
        user.PasswordHash = pemeriksaPassword.Hash(user, permintaan.Password);
        user.FotoKtm = namaFoto;
        user.StatusVerifikasi = StatusVerifikasi.Menunggu;
        user.VerifikasiDiajukanPada = sekarang;
        user.DiverifikasiPada = null;
        user.DiverifikasiOlehAdminId = null;
        user.AlasanPenolakan = null;
        if (sudahAda is null) db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(batal);
        }
        catch (DbUpdateException galat) when (GalatDb.Bentrok(galat))
        {
            // Kalah cepat dengan pendaftaran lain untuk NIM atau nomor yang sama.
            penyimpanKtm.Hapus(namaFoto);
            return Masalah(
                StatusCodes.Status409Conflict,
                "NIM atau nomor HP baru saja didaftarkan",
                "Ada pendaftaran lain dengan NIM atau nomor HP yang sama. Periksa lagi datamu.");
        }

        if (fotoLama is not null) penyimpanKtm.Hapus(fotoLama);

        var batas = sekarang.Add(BatasVerifikasi);
        return StatusCode(StatusCodes.Status201Created, new DaftarResponse(
            "Pendaftaran terkirim. Admin akan memverifikasi KTM-mu paling lambat 1x24 jam. "
            + "Setelah disetujui, masuk dengan NIM dan password yang kamu buat.",
            batas));
    }

    /// <summary>Masuk dengan NIM (atau nomor HP) dan password.</summary>
    /// <remarks>
    /// Identitas tidak terdaftar dan password salah dijawab sama persis. Status verifikasi
    /// (menunggu/ditolak) baru disebut SETELAH password terbukti benar, jadi hanya pemilik
    /// akunnya yang bisa tahu.
    /// </remarks>
    [EnableRateLimiting(BatasLaju.KebijakanTamu)]
    [HttpPost("masuk")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<MasukResponse>> Masuk(MasukRequest permintaan, CancellationToken batal)
    {
        var identitas = permintaan.Identitas.Trim();

        var izin = pembatasMasuk.Periksa(identitas);
        if (!izin.Boleh) return TerlaluSeringMencoba(izin.TungguLagi);

        var user = await PemeriksaPassword.MenurutIdentitas(db.Users, identitas)
            .SingleOrDefaultAsync(batal);

        if (!pemeriksaPassword.Cocok(user, permintaan.Password))
        {
            pembatasMasuk.CatatGagal(identitas);
            return Unauthorized(new ProblemDetails
            {
                Title = IdentitasAtauPasswordSalah,
                Status = StatusCodes.Status401Unauthorized,
            });
        }

        pembatasMasuk.Bersihkan(identitas);
        await db.SaveChangesAsync(batal); // menyimpan hash baru kalau perlu di-rehash

        if (user!.StatusVerifikasi == StatusVerifikasi.Menunggu)
        {
            var batas = (user.VerifikasiDiajukanPada ?? user.CreatedAt).Add(BatasVerifikasi);
            return Ditolak(
                "Akunmu masih diverifikasi admin",
                "KTM-mu sedang diperiksa admin, paling lambat 1x24 jam sejak mendaftar. "
                + "Coba masuk lagi setelah disetujui.",
                StatusVerifikasi.Menunggu,
                batas);
        }

        if (user.StatusVerifikasi == StatusVerifikasi.Ditolak)
        {
            return Ditolak(
                "Pendaftaranmu ditolak admin",
                "Pendaftaranmu ditolak admin. "
                + (user.AlasanPenolakan is { Length: > 0 } alasan ? $"Alasannya: {alasan}. " : "")
                + "Daftar ulang dengan NIM yang sama dan foto KTM yang benar.",
                StatusVerifikasi.Ditolak,
                null);
        }

        if (user.Ditangguhkan)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Akun ini sedang ditangguhkan",
                Detail = user.SuspendedReason is { Length: > 0 } alasan
                    ? $"Alasannya: {alasan}. Hubungi admin kalau menurutmu ini keliru."
                    : "Hubungi admin kalau menurutmu ini keliru.",
                Status = StatusCodes.Status403Forbidden,
            });
        }

        var (nilai, kedaluwarsa) = token.Terbitkan(user);
        return Ok(new MasukResponse(nilai, kedaluwarsa, UserResponse.Dari(user)));
    }

    /// <summary>Siapa pemilik token yang sedang dipakai.</summary>
    /// <remarks>
    /// Dipanggil aplikasi saat dibuka kembali, ketika ia punya token tersimpan tapi belum
    /// tahu itu milik siapa. Sengaja tidak menerima id sebagai parameter: yang ditanyakan
    /// adalah pemilik token ini, dan menerima id berarti membuat endpoint yang bisa dipakai
    /// membaca data akun orang lain.
    ///
    /// Perannya dibaca ulang dari basis data, bukan dari klaim di dalam token, karena peran
    /// bisa berubah setelah tokennya terbit: seseorang yang baru diangkat jadi runner tidak
    /// perlu menunggu tokennya kedaluwarsa untuk melihat permukaan runner, dan yang baru
    /// dicabut perannya tidak boleh terus melihatnya.
    /// </remarks>
    [Authorize]
    [HttpGet("saya")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserResponse>> Saya(CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == User.Id(), batal);

        // Token yang sah untuk akun yang sudah tidak ada diperlakukan sebagai tidak berwenang,
        // bukan sebagai tidak ditemukan. Bagi aplikasi keduanya berujung sama, yaitu masuk
        // lagi, dan 401 adalah jawaban yang sudah ditangani lapisan HTTP-nya.
        return user is null ? Unauthorized() : Ok(UserResponse.Dari(user));
    }

    /// <summary>Menyunting profil sendiri: nama, dan alamat bawaan.</summary>
    /// <remarks>
    /// Sebelum ini tidak ada cara mengubah apa pun tentang akun sendiri. Nama yang salah
    /// ketik saat mendaftar melekat selamanya, dan nama itu bukan urusan pribadi: ia yang
    /// dilihat runner saat menerima order, dan yang dilihat klien saat runner datang.
    ///
    /// Kolom alamat sendiri sudah ada sejak skema pertama dan tidak pernah ditulis satu
    /// baris pun. Ia ikut di setiap <see cref="UserResponse"/>, ikut di model mobile,
    /// lengkap dengan tempatnya di <c>copyWith</c> dan perbandingannya — dan isinya selalu
    /// null. Endpoint ini yang membuatnya berarti: alamat yang disimpan sekali lalu
    /// mengisi sendiri kolom yang paling sering diketik ulang di formulir order.
    ///
    /// Bukan alamat order. Order membawa alamatnya sendiri, karena satu orang memesan dari
    /// tempat yang berbeda-beda dan ke tempat yang berbeda-beda; menautkan order ke alamat
    /// akun berarti alamat order lama ikut berubah saat orangnya pindah kos, dan riwayat
    /// order yang berubah sendiri adalah riwayat yang tidak bisa dipakai menengahi apa pun.
    ///
    /// Nomor HP dan NIM sengaja tidak ikut, lihat <see cref="PerbaruiProfilRequest"/>.
    /// </remarks>
    [Authorize]
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPut("saya")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserResponse>> PerbaruiSaya(
        PerbaruiProfilRequest permintaan,
        CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == User.Id(), batal);
        if (user is null) return Unauthorized();

        var nama = permintaan.Nama.Trim();
        if (nama.Length == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Nama tidak boleh kosong",
                Detail = "Isi namamu, itu yang dilihat runner saat menerima ordermu.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        user.Name = nama;

        // Alamat kosong disimpan sebagai null, bukan sebagai string kosong. Keduanya
        // berarti "tidak ada", dan dua cara menuliskan hal yang sama berarti setiap
        // pembacanya harus memeriksa dua-duanya — termasuk pengisi otomatis di formulir
        // order, yang kalau lupa akan mengisinya dengan spasi.
        var alamat = permintaan.Alamat?.Trim();
        user.Address = string.IsNullOrEmpty(alamat) ? null : alamat;

        await db.SaveChangesAsync(batal);

        return Ok(UserResponse.Dari(user));
    }

    /// <summary>Mengganti password sendiri, dibuktikan dengan password lama.</summary>
    [Authorize]
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("saya/password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserResponse>> AturPassword(
        AturPasswordRequest permintaan,
        CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == User.Id(), batal);
        if (user is null) return Unauthorized();

        // Akun lama yang belum pernah punya password boleh mengatur yang pertama tanpa
        // password lama; selain itu password lama wajib benar.
        if (user.PasswordHash is not null
            && !pemeriksaPassword.Cocok(user, permintaan.PasswordLama ?? string.Empty))
        {
            return Masalah(
                StatusCodes.Status400BadRequest,
                "Password lama salah",
                "Password lama salah. Masukkan password yang sedang kamu pakai.");
        }

        user.PasswordHash = pemeriksaPassword.Hash(user, permintaan.Password);
        await db.SaveChangesAsync(batal);

        return Ok(UserResponse.Dari(user));
    }

    /// <summary>Mengganti nomor HP sendiri, dibuktikan dengan password.</summary>
    /// <remarks>
    /// Salah password dijawab 400, bukan 401: aplikasi memperlakukan 401 pada permintaan
    /// bertoken sebagai sesi yang ditolak dan mengeluarkan penggunanya.
    /// </remarks>
    [Authorize]
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("saya/nomor-hp")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserResponse>> GantiNomorHp(
        GantiNomorHpRequest permintaan,
        CancellationToken batal)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == User.Id(), batal);
        if (user is null) return Unauthorized();

        if (!pemeriksaPassword.Cocok(user, permintaan.Password))
        {
            return Masalah(
                StatusCodes.Status400BadRequest,
                "Password salah",
                "Password salah. Masukkan password akunmu untuk mengganti nomor HP.");
        }

        var noHpBaru = permintaan.NoHpBaru.Trim();
        if (noHpBaru == user.Phone)
        {
            return Masalah(StatusCodes.Status400BadRequest, "Ini nomor yang sama dengan sekarang", "Ini nomor yang sama dengan sekarang, tidak ada yang perlu diganti.");
        }

        if (await db.Users.AnyAsync(u => u.Phone == noHpBaru && u.Id != user.Id, batal))
        {
            return Masalah(
                StatusCodes.Status400BadRequest,
                "Nomor ini sudah dipakai akun lain",
                "Nomor ini sudah dipakai akun lain. Pastikan nomornya benar, atau hubungi admin kalau menurutmu ini keliru.");
        }

        var lama = user.Phone;
        user.Phone = noHpBaru;

        try
        {
            await db.SaveChangesAsync(batal);
        }
        catch (DbUpdateException galat) when (GalatDb.Bentrok(galat))
        {
            return Masalah(
                StatusCodes.Status400BadRequest,
                "Nomor ini sudah dipakai akun lain",
                "Nomor ini baru saja dipakai akun lain.");
        }

        log.LogWarning(
            "Nomor HP akun {UserId} diganti dari {NomorLama} ke {NomorBaru}.",
            user.Id, lama, user.Phone);

        return Ok(UserResponse.Dari(user));
    }

    private ObjectResult Ditolak(string judul, string detail, StatusVerifikasi status, DateTime? batas)
    {
        var masalah = new ProblemDetails
        {
            Title = judul,
            Detail = detail,
            Status = StatusCodes.Status403Forbidden,
        };
        masalah.Extensions["statusVerifikasi"] = status.ToString();
        if (batas is not null) masalah.Extensions["batasVerifikasiPada"] = batas;
        return StatusCode(StatusCodes.Status403Forbidden, masalah);
    }

    private ObjectResult Masalah(int status, string judul, string? detail) =>
        StatusCode(status, new ProblemDetails { Title = judul, Detail = detail, Status = status });

    private ObjectResult TerlaluSeringMencoba(TimeSpan tungguLagi)
    {
        // Invariant, bukan budaya mesin: nilai header HTTP bukan teks untuk dibaca orang.
        Response.Headers.RetryAfter = ((int)Math.Ceiling(tungguLagi.TotalSeconds))
            .ToString(CultureInfo.InvariantCulture);

        return StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails
        {
            Title = "Terlalu sering salah password",
            Detail = $"Terlalu sering salah password. Tunggu sekitar {Math.Max(1, (int)Math.Ceiling(tungguLagi.TotalMinutes))} menit sebelum mencoba lagi.",
            Status = StatusCodes.Status429TooManyRequests,
        });
    }
}

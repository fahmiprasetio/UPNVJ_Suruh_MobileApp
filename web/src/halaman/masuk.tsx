import { useState, type FormEvent } from 'react';
import { Navigate, useLocation } from 'react-router-dom';

import { useSesi } from '../auth/sesi';
import { pesanGalat } from '../komponen/keadaan';

/**
 * Masuk ke dashboard: NIM atau nomor HP, dan password. Satu langkah, tanpa kode OTP.
 *
 * Admin biasanya tidak punya NIM, jadi ia masuk dengan nomor HP-nya; mahasiswa yang
 * diangkat jadi admin boleh memakai NIM-nya. Backend yang membedakan keduanya (NIM UPNVJ
 * tidak pernah diawali 0, nomor HP selalu diawali 08).
 *
 * Tidak ada pendaftaran di sini, dan itu bukan kelalaian. Akun admin tidak pernah lahir
 * dari layar mana pun: ia dibuat lewat pendaftaran biasa di aplikasi mobile lalu diangkat
 * oleh admin lain (atau oleh `Admin:NomorHpAwal` untuk yang pertama).
 */
export function HalamanMasuk() {
  const { keadaan, masuk } = useSesi();
  const lokasi = useLocation();

  const [identitas, setIdentitas] = useState('');
  const [password, setPassword] = useState('');
  const [sibuk, setSibuk] = useState(false);
  const [galat, setGalat] = useState<unknown>(null);

  if (keadaan.tahap === 'masuk') {
    const tujuan = (lokasi.state as { tujuan?: string } | null)?.tujuan ?? '/order';
    return <Navigate to={tujuan} replace />;
  }

  async function kirim(peristiwa: FormEvent) {
    peristiwa.preventDefault();
    setSibuk(true);
    setGalat(null);
    try {
      await masuk(identitas.trim(), password);
    } catch (salah) {
      setGalat(salah);
    } finally {
      setSibuk(false);
    }
  }

  return (
    <main className="halaman-masuk">
      <div className="kartu kartu--masuk">
        <h1>Dashboard Admin</h1>
        <p className="halaman-masuk__keterangan">UPNVJ Suruh. Khusus akun berperan admin.</p>

        {/* Sengaja memakai kelas netral, bukan `keadaan--galat`. Sesi yang habis
            waktunya bukan kesalahan siapa pun, dan kotak merah di halaman masuk
            terbaca sebagai dashboard yang rusak sendiri. */}
        {keadaan.tahap === 'keluar' && keadaan.ditolak === true && (
          <p className="keadaan" role="status">
            Sesimu sudah berakhir. Masuk lagi, ya, tidak ada data yang hilang.
          </p>
        )}

        <form onSubmit={kirim}>
          <label htmlFor="identitas">NIM atau nomor HP</label>
          <input
            id="identitas"
            name="identitas"
            inputMode="numeric"
            autoComplete="username"
            maxLength={20}
            required
            value={identitas}
            onChange={(e) => setIdentitas(e.target.value)}
            disabled={sibuk}
          />
          <label htmlFor="password">Password</label>
          <input
            id="password"
            name="password"
            type="password"
            autoComplete="current-password"
            maxLength={100}
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            disabled={sibuk}
          />
          <button
            type="submit"
            className="tombol"
            disabled={sibuk || identitas.trim().length === 0 || password.length === 0}
          >
            {sibuk ? 'Memeriksa...' : 'Masuk'}
          </button>
        </form>

        {galat !== null && (
          <p className="keadaan keadaan--galat" role="alert">
            {pesanGalat(galat)}
          </p>
        )}

      </div>
    </main>
  );
}

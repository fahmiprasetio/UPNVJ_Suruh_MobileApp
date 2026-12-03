import { useCallback, useEffect, useState, type FormEvent } from 'react';

import { useSesi } from '../auth/sesi';
import {
  ambilFotoKtm,
  daftarVerifikasi,
  setujuiVerifikasi,
  tolakVerifikasi,
} from '../inti/api_admin';
import { formatTanggalJam } from '../inti/format';
import { gunakanMuat } from '../inti/gunakan_muat';
import type { StatusVerifikasi, VerifikasiAkun } from '../inti/tipe';
import { FormAlasan } from '../komponen/form_alasan';
import { Kosong, KotakGalat, Memuat, pesanGalat } from '../komponen/keadaan';

const penyaring: { nilai: StatusVerifikasi; label: string }[] = [
  { nilai: 'Menunggu', label: 'Menunggu' },
  { nilai: 'Disetujui', label: 'Disetujui' },
  { nilai: 'Ditolak', label: 'Ditolak' },
];

/** Batas panjang alasan, sama dengan `BatasMasukan.Deskripsi` di backend. */
const maxAlasan = 2000;

/**
 * Antrean verifikasi KTM pendaftar baru.
 *
 * Pendaftar sudah lolos pemeriksaan otomatis (OCR) sebelum sampai di sini, jadi yang
 * tersisa adalah keputusan manusia: apakah foto ini memang KTM orang itu. Admin dijanjikan
 * memutuskan paling lambat 1x24 jam; yang lewat ditandai merah supaya tidak terlupa.
 *
 * Disetujui berarti pendaftar bisa masuk sebagai klien. Menjadi runner tetap lewat
 * wawancara dan diangkat dari halaman Kelola Peran, bukan dari sini.
 */
export function HalamanVerifikasiAkun() {
  const { api } = useSesi();
  const [status, setStatus] = useState<StatusVerifikasi>('Menunggu');

  const ambil = useCallback(
    (sinyal: AbortSignal) => daftarVerifikasi(api, status, sinyal),
    [api, status],
  );
  const { data, memuat, galat, muatUlang } = gunakanMuat(ambil, { segarkanBerkala: true });

  return (
    <section className="verifikasi">
      <header className="pantauan__kepala">
        <h1>Verifikasi KTM</h1>
        <p className="pantauan__hitungan">
          Setujui atau tolak pendaftar baru paling lambat 1x24 jam sejak mereka mendaftar.
        </p>
      </header>

      <div className="pantauan__penyaring" role="group" aria-label="Saring menurut status">
        {penyaring.map((p) => (
          <button
            key={p.nilai}
            type="button"
            className={p.nilai === status ? 'cip cip--aktif' : 'cip'}
            aria-pressed={p.nilai === status}
            onClick={() => setStatus(p.nilai)}
          >
            {p.label}
          </button>
        ))}
      </div>

      {galat !== null && <KotakGalat galat={galat} cobaLagi={muatUlang} />}
      {memuat && data === null && <Memuat />}
      {data !== null && data.length === 0 && (
        <Kosong
          keterangan={
            status === 'Menunggu'
              ? 'Tidak ada pendaftar yang menunggu verifikasi.'
              : `Belum ada pendaftar yang ${status.toLowerCase()}.`
          }
        />
      )}
      {data !== null &&
        data.map((akun) => <KartuPendaftar key={akun.id} akun={akun} onBerubah={muatUlang} />)}
    </section>
  );
}

function KartuPendaftar({ akun, onBerubah }: { akun: VerifikasiAkun; onBerubah: () => void }) {
  const { api } = useSesi();
  const [lihatFoto, setLihatFoto] = useState(false);
  const [menolak, setMenolak] = useState(false);
  const [alasan, setAlasan] = useState('');
  const [sibuk, setSibuk] = useState(false);
  const [galat, setGalat] = useState<unknown>(null);

  async function setujui() {
    setSibuk(true);
    setGalat(null);
    try {
      await setujuiVerifikasi(api, akun.id);
      onBerubah();
    } catch (salah) {
      setGalat(salah);
    } finally {
      setSibuk(false);
    }
  }

  async function tolak(peristiwa: FormEvent) {
    peristiwa.preventDefault();
    setSibuk(true);
    setGalat(null);
    try {
      await tolakVerifikasi(api, akun.id, alasan.trim());
      setMenolak(false);
      onBerubah();
    } catch (salah) {
      setGalat(salah);
    } finally {
      setSibuk(false);
    }
  }

  return (
    <article className="kartu verifikasi__kartu" aria-label={`Pendaftar ${akun.nama}`}>
      <div className="verifikasi__kepala">
        <div>
          <h2 className="verifikasi__nama">{akun.nama}</h2>
          <p className="verifikasi__rincian">
            NIM <b>{akun.nim}</b> · {akun.noHp}
          </p>
          <p className="verifikasi__rincian">Mendaftar {formatTanggalJam(akun.diajukanPada)}</p>
        </div>
        <LencanaVerifikasi akun={akun} />
      </div>

      {akun.status !== 'Menunggu' && (
        <p className="verifikasi__rincian">
          {akun.status === 'Disetujui' ? 'Disetujui' : 'Ditolak'}
          {akun.namaAdmin ? ` oleh ${akun.namaAdmin}` : ''}
          {akun.diverifikasiPada ? `, ${formatTanggalJam(akun.diverifikasiPada)}` : ''}
          {akun.alasanPenolakan ? `. Alasan: ${akun.alasanPenolakan}` : ''}
        </p>
      )}

      <div className="pembatalan__tombol">
        <button type="button" className="tombol tombol--halus" onClick={() => setLihatFoto((v) => !v)}>
          {lihatFoto ? 'Sembunyikan KTM' : 'Lihat foto KTM'}
        </button>
        {akun.status === 'Menunggu' && !menolak && (
          <>
            <button type="button" className="tombol" disabled={sibuk} onClick={setujui}>
              {sibuk ? 'Menyimpan...' : 'Setujui'}
            </button>
            <button
              type="button"
              className="tombol tombol--bahaya"
              disabled={sibuk}
              onClick={() => {
                setMenolak(true);
                setGalat(null);
              }}
            >
              Tolak
            </button>
          </>
        )}
      </div>

      {lihatFoto && <FotoKtm userId={akun.id} nama={akun.nama} />}

      {menolak && (
        <FormAlasan
          idAlasan={`alasan-${akun.id}`}
          labelAlasan="Alasan penolakan (dibaca pendaftar saat mencoba masuk)"
          alasan={alasan}
          onUbahAlasan={setAlasan}
          maxPanjangAlasan={maxAlasan}
          placeholderAlasan="Misal: foto KTM buram, NIM tidak terbaca."
          sibuk={sibuk}
          labelKirim="Tolak pendaftaran"
          labelSedangKirim="Menolak..."
          onKirim={tolak}
          onUrungkan={() => {
            setMenolak(false);
            setGalat(null);
          }}
          galat={galat}
        />
      )}

      {!menolak && galat !== null && (
        <p className="keadaan keadaan--galat" role="alert">
          {pesanGalat(galat)}
        </p>
      )}
    </article>
  );
}

function LencanaVerifikasi({ akun }: { akun: VerifikasiAkun }) {
  if (akun.status === 'Disetujui') return <span className="lencana lencana--selesai">Disetujui</span>;
  if (akun.status === 'Ditolak') return <span className="lencana lencana--akhir">Ditolak</span>;
  if (akun.terlambat) return <span className="lencana lencana--terlambat">Lewat 1x24 jam</span>;
  return <span className="lencana lencana--utang">{sisaWaktu(akun.batasPada)}</span>;
}

/** "Sisa 5 jam" / "Sisa 40 menit" sampai batas 1x24 jam. */
export function sisaWaktu(batasPada: string, sekarang: Date = new Date()): string {
  const menit = Math.max(0, Math.floor((new Date(batasPada).getTime() - sekarang.getTime()) / 60_000));
  if (menit >= 60) return `Sisa ${Math.floor(menit / 60)} jam`;
  return `Sisa ${menit} menit`;
}

function FotoKtm({ userId, nama }: { userId: string; nama: string }) {
  const { api } = useSesi();
  const [url, setUrl] = useState<string | null>(null);
  const [galat, setGalat] = useState<unknown>(null);

  useEffect(() => {
    const kendali = new AbortController();
    let alamat: string | null = null;
    ambilFotoKtm(api, userId, kendali.signal)
      .then((blob) => {
        alamat = URL.createObjectURL(blob);
        setUrl(alamat);
      })
      .catch((salah) => {
        if (!kendali.signal.aborted) setGalat(salah);
      });

    // Blob URL dilepas saat foto ditutup, supaya foto identitas tidak tinggal di memori
    // peramban lebih lama dari yang perlu.
    return () => {
      kendali.abort();
      if (alamat) URL.revokeObjectURL(alamat);
    };
  }, [api, userId]);

  if (galat !== null) return <KotakGalat galat={galat} />;
  if (url === null) return <Memuat keterangan="Memuat foto KTM..." />;
  return <img className="verifikasi__foto" src={url} alt={`Foto KTM ${nama}`} />;
}

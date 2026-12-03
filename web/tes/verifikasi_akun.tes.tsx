import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

import { PenyediaSesi } from '../src/auth/sesi';
import { HalamanVerifikasiAkun, sisaWaktu } from '../src/halaman/verifikasi_akun';
import { KlienApi } from '../src/inti/klien_api';
import type { VerifikasiAkun } from '../src/inti/tipe';
import { buatTiruanHub } from './dukungan_hub';

function pendaftar(ubah: Partial<VerifikasiAkun> = {}): VerifikasiAkun {
  const diajukan = new Date();
  return {
    id: 'u-1',
    nama: 'Dina Rahmawati',
    nim: '2210511087',
    noHp: '081234567890',
    status: 'Menunggu',
    diajukanPada: diajukan.toISOString(),
    batasPada: new Date(diajukan.getTime() + 24 * 3_600_000).toISOString(),
    terlambat: false,
    diverifikasiPada: null,
    namaAdmin: null,
    alasanPenolakan: null,
    ...ubah,
  };
}

function jawaban(status: number, badan: unknown): Response {
  return new Response(JSON.stringify(badan), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function pasang(ambil: ReturnType<typeof vi.fn>) {
  const buatKlien = (bacaToken: () => string | null) =>
    new KlienApi(bacaToken, 'http://uji', ambil as unknown as typeof fetch);

  return render(
    <MemoryRouter>
      <PenyediaSesi buatKlien={buatKlien} buatHub={buatTiruanHub}>
        <HalamanVerifikasiAkun />
      </PenyediaSesi>
    </MemoryRouter>,
  );
}

describe('HalamanVerifikasiAkun', () => {
  it('menampilkan pendaftar yang menunggu beserta NIM dan sisa waktunya', async () => {
    const ambil = vi.fn().mockResolvedValue(jawaban(200, [pendaftar()]));
    pasang(ambil);

    expect(await screen.findByText('Dina Rahmawati')).toBeInTheDocument();
    expect(screen.getByText('2210511087')).toBeInTheDocument();
    expect(screen.getByText(/Sisa 2[34] jam/)).toBeInTheDocument();
    expect(String(ambil.mock.calls[0]![0])).toContain('/api/admin/verifikasi?status=Menunggu');
  });

  it('menandai pendaftar yang lewat 1x24 jam', async () => {
    const ambil = vi.fn().mockResolvedValue(jawaban(200, [pendaftar({ terlambat: true })]));
    pasang(ambil);

    expect(await screen.findByText('Lewat 1x24 jam')).toBeInTheDocument();
  });

  it('menyetujui lewat endpoint setujui lalu memuat ulang antrean', async () => {
    const ambil = vi
      .fn()
      .mockResolvedValueOnce(jawaban(200, [pendaftar()]))
      .mockResolvedValueOnce(jawaban(200, pendaftar({ status: 'Disetujui' })))
      .mockResolvedValue(jawaban(200, []));
    pasang(ambil);

    fireEvent.click(await screen.findByRole('button', { name: 'Setujui' }));

    await waitFor(() => expect(screen.getByText('Tidak ada pendaftar yang menunggu verifikasi.')).toBeInTheDocument());
    const panggilan = ambil.mock.calls[1]!;
    expect(String(panggilan[0])).toBe('http://uji/api/admin/verifikasi/u-1/setujui');
    expect((panggilan[1] as RequestInit).method).toBe('POST');
  });

  it('menolak dengan alasan yang ditulis admin', async () => {
    const ambil = vi
      .fn()
      .mockResolvedValueOnce(jawaban(200, [pendaftar()]))
      .mockResolvedValueOnce(jawaban(200, pendaftar({ status: 'Ditolak' })))
      .mockResolvedValue(jawaban(200, []));
    pasang(ambil);

    fireEvent.click(await screen.findByRole('button', { name: 'Tolak' }));
    fireEvent.change(screen.getByLabelText(/Alasan penolakan/), {
      target: { value: 'Foto KTM buram.' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Tolak pendaftaran' }));

    await waitFor(() => expect(ambil).toHaveBeenCalledTimes(3));
    const panggilan = ambil.mock.calls[1]!;
    expect(String(panggilan[0])).toBe('http://uji/api/admin/verifikasi/u-1/tolak');
    expect(JSON.parse((panggilan[1] as RequestInit).body as string)).toEqual({
      alasan: 'Foto KTM buram.',
    });
  });

  it('pindah ke daftar yang ditolak saat penyaringnya dipilih', async () => {
    const ambil = vi.fn().mockResolvedValue(jawaban(200, []));
    pasang(ambil);

    fireEvent.click(await screen.findByRole('button', { name: 'Ditolak' }));

    await waitFor(() =>
      expect(ambil.mock.calls.some((c) => String(c[0]).includes('status=Ditolak'))).toBe(true),
    );
  });
});

describe('sisaWaktu', () => {
  it('menyebut jam kalau masih lebih dari satu jam, menit kalau kurang', () => {
    const sekarang = new Date('2026-12-03T00:00:00Z');
    expect(sisaWaktu('2026-12-03T05:30:00Z', sekarang)).toBe('Sisa 5 jam');
    expect(sisaWaktu('2026-12-03T00:40:00Z', sekarang)).toBe('Sisa 40 menit');
    expect(sisaWaktu('2026-12-02T23:00:00Z', sekarang)).toBe('Sisa 0 menit');
  });
});

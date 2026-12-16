# GP Split VPN Portable (Windows x64 & ARM64)

Aplikasi GUI Windows portabel untuk **GlobalProtect VPN** dengan mode **Split-Tunnel berbasis IP Whitelist**.

Cukup masukkan daftar IP/subnet tertentu yang memang perlu lewat VPN — seluruh koneksi internet lainnya (browser, web AI, download, meeting, dll.) tetap berjalan **direct** tanpa terhambat VPN.

> **Tanpa install GP Connect & tanpa install driver tambahan.** Paket portable mendukung **Windows 10/11 x64 (Intel/AMD)** dan **Windows 11 ARM64** secara otomatis.

### Download Cepat
- **[Download GP-Split-VPN-Portable.zip (Windows x64 & ARM64)](https://github.com/zulfikar-jkt/gp-split-portable/releases/latest/download/GP-Split-VPN-Portable.zip)**
- Atau lihat semua versi di halaman **[Releases](https://github.com/zulfikar-jkt/gp-split-portable/releases/latest)**

---

## Fitur & Kapabilitas

- **Split-Tunnel IP Whitelist** — Hanya IPv4 atau subnet CIDR di tabel whitelist yang diarahkan ke tunnel VPN; default route `0.0.0.0/0` tetap direct.
- **Live Apply Whitelist** — Tambah/hapus IP dan klik **Simpan & Terapkan** langsung saat VPN sedang tersambung tanpa perlu disconnect.
- **Auto-Cleanup NRPT Wildcard (`.`)** — Otomatis membersihkan policy DNS wildcard milik VPN agar DNS koneksi direct tidak ikut terblokir/melambat.
- **Portable Universal (`x64` + `ARM64`)** — Mendeteksi arsitektur native OS (`IsWow64Process2`) dan otomatis memakai engine `bin\x64` atau `bin\arm64`, lengkap dengan `wintun.dll` *WHQL-signed*.
- **SAML Auto-Login Headless + Cookie Cache** — Mendukung autentikasi SSO/SAML (Entra ID + form login/ISAM) dan menyimpan cookie cache agar tidak login berulang selama sesi masih valid.
- **Penyimpanan Password Terenkripsi (Windows DPAPI)** — Password tidak pernah disimpan dalam bentuk teks biasa; hanya bisa didekripsi oleh akun Windows yang menyimpannya.
- **Auto-Reconnect + Maks. Retry** — Otomatis menyambung ulang jika koneksi putus, rekey, atau setelah laptop bangun dari *sleep* (batas percobaan dapat diatur, default `10x`).
- **System Tray + Single-Instance** — Tombol *Minimize* langsung menyembunyikan aplikasi ke system tray dengan indikator warna:
  - 🟢 **Hijau**: Connected
  - 🟡 **Kuning**: Connecting / Reconnecting
  - ⚪ **Abu-abu**: Disconnected
  - 🔴 **Merah**: Auth Error
  - Menjalankan `.exe` lagi saat sudah aktif akan membuka jendela yang sedang berjalan (tidak membuka aplikasi ganda).

---

## Cara Pakai (Untuk Pengguna)

### 1. Download & Ekstrak
1. Unduh **[GP-Split-VPN-Portable.zip](https://github.com/zulfikar-jkt/gp-split-portable/releases/latest/download/GP-Split-VPN-Portable.zip)** (atau melalui halaman [Releases](https://github.com/zulfikar-jkt/gp-split-portable/releases/latest)).
2. **Ekstrak seluruh isi ZIP** ke satu folder (misal `D:\Tools\GP-Split-VPN`).
   > ⚠️ **Penting:** Jangan hanya mengambil `GP-Split-VPN.exe` saja tanpa folder `bin\`.

### 2. Jalankan Aplikasi
1. Klik dua kali **`GP-Split-VPN.exe`**, lalu klik **Yes** pada prompt UAC (*Administrator* diperlukan oleh Windows untuk memuat adapter Wintun dan mengatur tabel routing IP).
2. Pastikan status di pojok kiri bawah menampilkan:
   `gpclient: OK · portable x64 • Admin` (atau `portable arm64`).

### 3. Apa Saja yang Perlu Diisi?

#### Tab **Login & Pengaturan**
| Field | Wajib? | Penjelasan & Contoh |
|---|---|---|
| **Portal URL** | **Wajib** | Hostname portal GlobalProtect Anda, tanpa `https://`. Contoh: `vpn.company.com` |
| **Email (Entra ID / Microsoft)** | Opsional | Email SSO untuk mempercepat `login_hint` saat autentikasi SAML. Contoh: `nama@company.com` |
| **Username (ID Login)** | **Wajib** *(jika SAML form)* | ID login yang digunakan di halaman autentikasi perusahaan Anda. |
| **Password** | **Wajib** *(jika SAML form)* | Password login. Disimpan lokal terenkripsi **Windows DPAPI** di `gp-split-vpn.json`. |
| **Pakai Cookie Cache** | Disarankan ON | Memakai ulang cookie sesi selama belum expired agar connect/reconnect lebih cepat. |
| **Auto-reconnect bila putus** | Disarankan ON | Menyambung ulang otomatis bila koneksi putus / sleep. |
| **Maks. Retry** | Default `10` | Jumlah maksimal percobaan reconnect berturut-turut (`0` = tanpa batas). |

Klik **`Simpan Pengaturan`** setelah mengisi.

> **Tips Gateway (Opsional):** Secara default aplikasi memakai `--auto-gateway`. Jika portal Anda punya banyak gateway dan Anda ingin mengunci ke gateway tertentu, tutup aplikasi lalu isi field `"Gateway": "gateway-anda.example.com"` di file `gp-split-vpn.json` yang terbentuk di sebelah `.exe`.

#### Tab **IP Whitelist**
| Kolom | Wajib? | Contoh |
|---|---|---|
| **IP / CIDR \*** | **Wajib** | `10.0.0.10` (single IP `/32`) atau `10.0.0.0/16` (subnet) |
| **Catatan (Opsional)** | Opsional | `SSH Server Prod`, `Portal Internal`, dll. |

Gunakan **`+ Tambah IP`** / **`Hapus Baris`**, lalu klik **`Simpan & Terapkan`**.

### 4. Connect & Monitor
1. Klik tombol **`Connect`** di kanan atas.
2. Saat tersambung, panel atas menampilkan **VPN IP & Mode** (`ESP`/`HTTPS`), **Sisa Sesi** (*countdown*), dan jumlah **IP aktif**.
3. Klik **Minimize (`_`)** agar aplikasi berjalan senyap di system tray. Klik ikon tray untuk membuka kembali.

---

## Cara Build Sendiri dari Source

Tidak perlu Visual Studio — cukup **Windows 10/11** + PowerShell (memakai `csc.exe` `.NET Framework 4.8` bawaan Windows).

### 1. Compile Aplikasi GUI saja (`GP-Split-VPN.exe`)
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

### 2. Build Paket Portable ZIP Lengkap (`x64` + `ARM64`)
Unduh rilis resmi [GlobalProtect-openconnect (GP Connect)](https://github.com/yuezk/GlobalProtect-openconnect/releases) (`v3.7.1` atau lebih baru) untuk Windows `x64` dan `ARM64`, lalu susun folder `bin\` seperti berikut:

```text
bin/
├── x64/
│   ├── gpauth.exe
│   ├── gp-posture.exe
│   ├── build-info.json
│   ├── VCRUNTIME140.dll
│   ├── VCRUNTIME140_1.dll
│   └── cli/
│       ├── gpclient.exe
│       ├── wintun.dll
│       ├── libopenconnect-5.dll
│       └── (...DLL lainnya dari payload/cli/)
├── arm64/
│   ├── gpauth.exe
│   ├── gp-posture.exe
│   ├── build-info.json
│   ├── VCRUNTIME140.dll
│   └── cli/
│       ├── gpclient.exe
│       ├── wintun.dll
│       ├── libopenconnect-5.dll
│       └── (...DLL lainnya dari payload/cli/)
└── licenses/
    ├── GP.txt
    ├── OpenConnect.txt
    └── Wintun.txt
```

Lalu jalankan:
```powershell
powershell -ExecutionPolicy Bypass -File .\build-portable.ps1
```
Output **`GP-Split-VPN-Portable.zip`** akan terbentuk tanpa menyertakan `gp-split-vpn.json` atau cookie lokal.

### 3. Menjalankan Automated Self-Test
```powershell
.\GP-Split-VPN.exe --self-test
```
Hasil pengujian tertulis ke `selftest_result.txt`.

---

## Untuk Pengguna AI / Coding Agents

Repository ini sudah dilengkapi panduan khusus untuk AI coding agent di **[AGENTS.md](AGENTS.md)** (berisi arsitektur file, batasan compiler C# 5 / `.NET Framework 4.8`, detail integrasi `gpclient.exe`, cara build & test, serta daftar *gotchas* yang tidak boleh di-regress).

Jika Anda meng-clone repo ini bersama AI assistant (Antigravity, Claude Code, Codex, Cursor, dll.), cukup arahkan AI untuk membaca `AGENTS.md` terlebih dahulu sebelum memodifikasi kode.

---

## Keamanan & Privasi

- File konfigurasi lokal **`gp-split-vpn.json`** dibuat otomatis di folder aplikasi saat pertama kali dijalankan dan sudah masuk `.gitignore`.
- Password dienkripsi menggunakan **Windows DPAPI (`DataProtectionScope.CurrentUser`)** sehingga tidak bisa dipakai di komputer atau akun Windows lain.
- **Jangan pernah** membagikan atau meng-commit `gp-split-vpn.json` maupun file `cookie.bin`.

---

## Lisensi & Atribusi

- Kode GUI wrapper & controller di repository ini berlisensi **[MIT License](LICENSE)**.
- Paket binary portable (di halaman Releases) menggunakan komponen open-source pihak ketiga:
  - [`yuezk/GlobalProtect-openconnect`](https://github.com/yuezk/GlobalProtect-openconnect) (`gpclient` CLI) — **GPL-3.0**
  - [OpenConnect](https://www.infradead.org/openconnect/) (`libopenconnect`) — **LGPL-2.1**
  - [Wintun](https://www.wintun.net/) (`wintun.dll`) — **GPL-2.0 / Prebuilt WHQL-signed driver**

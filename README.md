# SpotifyBar

Windows 11 görev çubuğuna yerleşen küçük bir Spotify widget'ı: albüm kapağı, şarkı adı, sanatçı ve önceki / oynat-durdur / sonraki düğmeleri.

Windows'un yerleşik medya API'sini (System Media Transport Controls) kullanır. Spotify'a giriş yapmak, API anahtarı ya da Premium gerekmez.

## Özellikler
- Kapak, şarkı adı ve sanatçı; şarkı değişince otomatik güncellenir
- Önceki / oynat-durdur / sonraki düğmeleri
- Kapağa veya şarkı adına tıklayınca Spotify öne gelir
- Basılı tutup sürükleyerek görev çubuğu üzerinde konumu değiştirilebilir (konum hatırlanır)
- Spotify kapalıyken ve tam ekran uygulamalarda gizlenir
- Açık / koyu Windows temasına uyum
- Sağ tık menüsü: "Windows ile başlat", "Spotify'ı aç", "Kapat"

## Gereksinimler
- Windows 10 (2004+) veya Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (derlemek için)

## Derleme ve çalıştırma
```powershell
dotnet publish -c Release -o app
.\app\SpotifyBar.exe
```

Ayarlar `%APPDATA%\SpotifyBar\settings.json` dosyasında tutulur.

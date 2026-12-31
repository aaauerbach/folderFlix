# FolderFlix

Catálogo e player portátil para séries locais no Windows.

## Como usar

1. Dê dois cliques em `FolderFlix.exe` na raiz.
2. O app abre `src\dist\FolderFlix\FolderFlix.exe`. Na primeira vez, o arquivo publica essa pasta.
3. Escolha a pasta raiz das séries.
4. Na primeira reprodução, escolha o player padrão (VLC, mpv, MPC-HC ou PotPlayer).
5. O progresso fica em `.series-progress.json` na pasta de cada série.

O aplicativo precisa continuar aberto (pode minimizar) para gravar o tempo a cada 10 segundos.

## Requisitos

- Windows 10/11 x64
- Microsoft Edge WebView2 Runtime (Evergreen)
- Pelo menos um player: VLC, mpv, MPC-HC ou PotPlayer

## Publicar a pasta portátil

```powershell
dotnet publish src\FolderFlix\FolderFlix.csproj -c Release -r win-x64 --self-contained true -o src\dist\FolderFlix
```

Copie a pasta `src\dist\FolderFlix` para qualquer lugar. Não precisa instalar o .NET no computador de destino.

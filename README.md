# FolderFlix

Catálogo e player portátil para séries locais no Windows.

## Baixar

A versão **v1.0** está na [release v1.0](https://github.com/aaauerbach/folderFlix/releases/tag/v1.0). Extraia o zip, publique com `.\publish.ps1` e abra `FolderFlix.cmd`.

## Como usar

1. Rode `.\publish.ps1` e abra `FolderFlix.cmd` na raiz.
2. Escolha a pasta raiz das séries.
3. Na primeira reprodução, escolha o player padrão (VLC, mpv, MPC-HC ou PotPlayer).
4. O progresso fica em `.series-progress.json` na pasta de cada série.

O aplicativo precisa continuar aberto (pode minimizar) para gravar o tempo a cada 10 segundos.

## Requisitos

- Windows 10/11 x64
- Microsoft Edge WebView2 Runtime (Evergreen)
- Pelo menos um player: VLC, mpv, MPC-HC ou PotPlayer

## Publicar a pasta portátil

```powershell
.\publish.ps1
```

O `publish.ps1` gera a pasta portátil e um atalho local `FolderFlix.lnk`. Esse atalho fica só nesta máquina. Para abrir em outro computador, use `FolderFlix.cmd`. Copie a pasta `dist\FolderFlix` para qualquer lugar. Não precisa instalar o .NET no computador de destino.

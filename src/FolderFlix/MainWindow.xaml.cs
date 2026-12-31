using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using FolderFlix.Models;
using FolderFlix.Services;

namespace FolderFlix;

public partial class MainWindow : Window
{
    private AppHost? _host;
    private string? _libraryRoot;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _host?.Shutdown();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException("WebView2 não encontrado.");
        }
        catch
        {
            ShowFallback("O Microsoft Edge WebView2 Runtime não está instalado neste computador. Instale o runtime Evergreen para abrir o FolderFlix.");
            return;
        }

        try
        {
            var userData = Path.Combine(FileUtil.AppDirectory, "WebView2Data");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            await WebView.EnsureCoreWebView2Async(env);

            var wwwroot = Path.Combine(FileUtil.AppDirectory, "wwwroot");
            WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "app.folderflix",
                wwwroot,
                CoreWebView2HostResourceAccessKind.Allow);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            var dataRoot = FileUtil.DataRoot;
            Directory.CreateDirectory(dataRoot);
            WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "data.folderflix",
                dataRoot,
                CoreWebView2HostResourceAccessKind.Allow);

            WebView.CoreWebView2.AddWebResourceRequestedFilter(
                "https://lib.folderflix/*",
                CoreWebView2WebResourceContext.All);
            WebView.CoreWebView2.AddWebResourceRequestedFilter(
                "https://data.folderflix/*",
                CoreWebView2WebResourceContext.All);
            WebView.CoreWebView2.WebResourceRequested += CoreWebView2_WebResourceRequested;
            WebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

            _host = new AppHost(ToWebUrl, MapLibrary);
            WebView.CoreWebView2.Navigate("https://app.folderflix/index.html");
        }
        catch (Exception ex)
        {
            ShowFallback("Não foi possível iniciar o WebView2. " + ex.Message);
        }
    }

    private void MapLibrary(string folder)
    {
        _libraryRoot = Path.GetFullPath(folder);
        WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "lib.folderflix",
            _libraryRoot,
            CoreWebView2HostResourceAccessKind.Allow);
    }

    private void CoreWebView2_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (WebView.CoreWebView2 is null)
            return;

        try
        {
            var uri = new Uri(e.Request.Uri);
            var host = uri.Host;
            string rootFolder;
            if (string.Equals(host, "data.folderflix", StringComparison.OrdinalIgnoreCase))
                rootFolder = FileUtil.DataRoot;
            else if (string.Equals(host, "lib.folderflix", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(_libraryRoot))
                rootFolder = _libraryRoot;
            else
                return;

            var relative = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'))
                .Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relative))
                return;

            var fullPath = Path.GetFullPath(Path.Combine(rootFolder, relative));
            var root = Path.GetFullPath(rootFolder)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
                return;

            var stream = File.OpenRead(fullPath);
            e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(
                stream,
                200,
                "OK",
                $"Content-Type: {MimeFromExtension(fullPath)}\nAccess-Control-Allow-Origin: *");
        }
        catch
        {
            // deixa o mapeamento virtual tentar servir o arquivo
        }
    }

    private static string MimeFromExtension(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream"
    };

    private string? ToWebUrl(string fullPath)
    {
        if (FileUtil.IsUnderDataRoot(fullPath))
            return ToHostUrl("data.folderflix", FileUtil.DataRoot, fullPath);
        if (string.IsNullOrWhiteSpace(_libraryRoot))
            return null;
        return ToHostUrl("lib.folderflix", _libraryRoot, fullPath);
    }

    private static string ToHostUrl(string host, string root, string fullPath)
    {
        var relative = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        var encoded = string.Join("/", relative.Split('/').Select(Uri.EscapeDataString));
        return "https://" + host + "/" + encoded;
    }

    private async void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        HostResponse response;
        string id = "";
        try
        {
            var request = JsonUtil.Deserialize<HostRequest>(e.WebMessageAsJson)
                          ?? throw new InvalidOperationException("Pedido inválido.");
            id = request.Id;
            if (_host is null)
                throw new InvalidOperationException("Aplicativo ainda não iniciou.");

            var data = await _host.HandleAsync(request.Action, request.Payload);
            response = new HostResponse { Id = id, Ok = true, Data = data };
        }
        catch (Exception ex)
        {
            response = new HostResponse { Id = id, Ok = false, Error = ex.Message };
        }

        WebView.CoreWebView2.PostWebMessageAsJson(JsonUtil.Serialize(response));
    }

    private void ShowFallback(string message)
    {
        WebView.Visibility = Visibility.Collapsed;
        FallbackPanel.Visibility = Visibility.Visible;
        FallbackText.Text = message;
    }

    private void OpenWebViewLink_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://developer.microsoft.com/microsoft-edge/webview2/",
            UseShellExecute = true
        });
    }
}

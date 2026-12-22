using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Lumo
{
    public sealed class UpdateInfo
    {
        public Version Version;
        public string Notes;       // texto da versão nova
        public string Url;         // instalador
        public string Sha256;      // conferência do arquivo, quando o GitHub informa
        public string Page;        // página da versão no GitHub
        public string LocalFile;   // instalador já baixado
    }

    /// <summary>
    /// Procura versões novas nos Releases do GitHub (repositório público, sem chave),
    /// baixa o instalador e roda em modo silencioso. O Windows pede permissão e o Lumo abre sozinho de novo.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "KevinCaldini/lumo";
        public static string RepoUrl => "https://github.com/" + Repo;

        public static Version Current
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }
        public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

        public static UpdateInfo Ready { get; private set; }   // versão nova já baixada
        public static event Action<UpdateInfo> UpdateReady;

        static readonly HttpClient Http = MakeClient();
        static HttpClient MakeClient()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Lumo-Updater/" + CurrentText);
            return h;
        }

        public enum Result { UpToDate, Found, NoReleases, Offline }

        /// <summary>Pergunta ao GitHub qual é a versão mais nova.</summary>
        public static async Task<(Result, UpdateInfo)> CheckAsync()
        {
            try
            {
                var info = await FromReleasesAsync() ?? await FromRepoFileAsync();
                if (info == null) { Log("nenhuma versão publicada"); return (Result.NoReleases, null); }
                Log($"instalada {CurrentText}, mais nova {info.Version}");
                if (info.Version <= Current || info.Url == null) return (Result.UpToDate, info);
                return (Result.Found, info);
            }
            catch (Exception ex)
            {
                Log("não consegui verificar (" + ex.Message + ")");
                return (Result.Offline, null);
            }
        }

        static async Task<UpdateInfo> FromReleasesAsync()
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
            if (!Version.TryParse(tag, out var v)) return null;
            var info = new UpdateInfo
            {
                Version = new Version(v.Major, v.Minor, Math.Max(0, v.Build)),
                Notes = root.TryGetProperty("body", out var b) ? b.GetString() : "",
                Page = root.TryGetProperty("html_url", out var h) ? h.GetString() : RepoUrl + "/releases",
            };
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (!name.StartsWith("Lumo-Instalador", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                info.Url = a.GetProperty("browser_download_url").GetString();
                if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString().StartsWith("sha256:"))
                    info.Sha256 = d.GetString().Substring(7);
                break;
            }
            return info;
        }

        // Reserva: arquivo updates/latest.json no próprio repositório
        static async Task<UpdateInfo> FromRepoFileAsync()
        {
            var baseUrl = $"https://raw.githubusercontent.com/{Repo}/main/updates/";
            using var resp = await Http.GetAsync(baseUrl + "latest.json");
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (!Version.TryParse((root.GetProperty("version").GetString() ?? "").TrimStart('v', 'V'), out var v)) return null;
            return new UpdateInfo
            {
                Version = new Version(v.Major, v.Minor, Math.Max(0, v.Build)),
                Notes = root.TryGetProperty("notes", out var n) ? n.GetString() : "",
                Url = baseUrl + Uri.EscapeDataString(root.GetProperty("file").GetString()),
                Sha256 = root.TryGetProperty("sha256", out var s) ? s.GetString() : null,
                Page = RepoUrl,
            };
        }

        /// <summary>Baixa o instalador para a pasta temporária.</summary>
        public static async Task<bool> DownloadAsync(UpdateInfo info)
        {
            if (Ready != null && Ready.Version == info.Version) return true;
            if (string.IsNullOrEmpty(info.Sha256)) { Log($"versão {info.Version} sem SHA-256 publicado, não baixada"); return false; }
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "Lumo-atualizacao");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"Lumo-Instalador-{info.Version}.exe");
                var tmp = file + ".baixando";
                using (var resp = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    using var fs = File.Create(tmp);
                    await resp.Content.CopyToAsync(fs);
                }
                {
                    using var fs = File.OpenRead(tmp);
                    var hash = Convert.ToHexString(SHA256.HashData(fs));
                    if (!hash.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log("arquivo baixado não confere, descartado");
                        fs.Close();
                        File.Delete(tmp);
                        return false;
                    }
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
                info.LocalFile = file;
                Ready = info;
                Log($"versão {info.Version} baixada");
                UpdateReady?.Invoke(info);
                return true;
            }
            catch (Exception ex)
            {
                Log("falha ao baixar (" + ex.Message + ")");
                return false;
            }
        }

        /// <summary>Roda o instalador em modo silencioso. Ele fecha o Lumo, instala e abre de novo.</summary>
        public static bool Install()
        {
            var info = Ready;
            if (info?.LocalFile == null || !File.Exists(info.LocalFile)) return false;
            if (string.IsNullOrEmpty(info.Sha256)) { Log("versão sem SHA-256 publicado, não instalada"); return false; }
            try
            {
                // O arquivo fica na pasta temporária, onde outros programas podem escrever.
                // Antes de rodar como administrador: trava o arquivo contra escrita, troca e
                // exclusão, confere o SHA-256 de novo e só solta a trava depois de iniciar.
                using (var lockFs = new FileStream(info.LocalFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var hash = Convert.ToHexString(SHA256.HashData(lockFs));
                    if (!hash.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log("instalador mudou depois de baixado, não instalado");
                        Ready = null;
                        return false;
                    }
                    App.SaveSettings();
                    Process.Start(new ProcessStartInfo(info.LocalFile, "/S /UPDATE") { UseShellExecute = true, Verb = "runas" });
                }
                return true;
            }
            catch (Exception ex)
            {
                // a pessoa clicou em "Não" no aviso do Windows
                Log("instalador não iniciado (" + ex.Message + ")");
                return false;
            }
        }

        /// <summary>Procura e baixa sozinho, sem incomodar. Avisa só quando a versão nova estiver pronta.</summary>
        public static async Task BackgroundCheckAsync()
        {
            var (r, info) = await CheckAsync();
            if (r == Result.Found) await DownloadAsync(info);
        }

        /// <summary>Apaga a chave de acesso das versões antigas (o repositório agora é público).</summary>
        public static void RemoveOldToken()
        {
            try { var f = Path.Combine(Store.Dir, "token.bin"); if (File.Exists(f)) File.Delete(f); } catch { }
        }

        static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                File.AppendAllText(Path.Combine(Store.Dir, "atualizacoes.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}

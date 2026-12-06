using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Lumo
{
    /// <summary>Procura e instala novas versões publicadas nos Releases do GitHub (repositório privado).</summary>
    public static class Updater
    {
        const string Owner = "KevinCaldini";
        const string Repo = "lumo";
        static readonly string TokenFile = Path.Combine(Store.Dir, "token.bin");

        public class UpdateInfo
        {
            public Version Version;
            public string Tag;
            public string Notes;
            public long AssetId;
            public string AssetName;
        }

        public static Version CurrentVersion
        {
            get
            {
                var v = typeof(Updater).Assembly.GetName().Version ?? new Version(1, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        // ---------------------------------------------------------- token (guardado só neste PC, criptografado pelo Windows)

        public static bool HasToken => File.Exists(TokenFile);

        public static void SaveToken(string token)
        {
            Directory.CreateDirectory(Store.Dir);
            if (string.IsNullOrWhiteSpace(token)) { try { File.Delete(TokenFile); } catch { } return; }
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(token.Trim()), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(TokenFile, data);
        }

        static string LoadToken()
        {
            try
            {
                if (!File.Exists(TokenFile)) return null;
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), null, DataProtectionScope.CurrentUser));
            }
            catch { return null; }
        }

        static HttpClient Client(string token)
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Lumo", CurrentVersion.ToString()));
            c.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            if (!string.IsNullOrEmpty(token)) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return c;
        }

        // ---------------------------------------------------------- verificar

        /// <summary>Retorna a versão nova, ou null se já estiver atualizado. Lança exceção com mensagem amigável em caso de erro.</summary>
        public static async Task<UpdateInfo> CheckAsync()
        {
            var token = LoadToken();
            if (string.IsNullOrEmpty(token)) throw new Exception("Cole a chave de acesso do GitHub primeiro.");
            using var c = Client(token);
            c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            var resp = await c.GetAsync($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest");
            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new Exception("A chave de acesso é inválida ou expirou.");
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) throw new Exception("Nenhuma versão publicada encontrada (ou a chave não tem acesso ao repositório lumo).");
            if (!resp.IsSuccessStatusCode) throw new Exception("O GitHub respondeu com erro " + (int)resp.StatusCode + ".");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver)) return null;
            ver = new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));
            if (ver <= CurrentVersion) return null;

            var asset = root.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => (a.GetProperty("name").GetString() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind == JsonValueKind.Undefined) throw new Exception("A versão " + tag + " não tem instalador anexado.");

            return new UpdateInfo
            {
                Version = ver,
                Tag = tag,
                Notes = root.TryGetProperty("body", out var b) ? b.GetString() : "",
                AssetId = asset.GetProperty("id").GetInt64(),
                AssetName = asset.GetProperty("name").GetString()
            };
        }

        // ---------------------------------------------------------- baixar e instalar

        public static async Task DownloadAndInstallAsync(UpdateInfo info, IProgress<double> progress)
        {
            var token = LoadToken();
            var dest = Path.Combine(Path.GetTempPath(), "Lumo-Atualizacao-" + info.Version + ".exe");

            using (var c = Client(token))
            {
                c.Timeout = TimeSpan.FromMinutes(10);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Owner}/{Repo}/releases/assets/{info.AssetId}");
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
                using var resp = await c.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) throw new Exception("Não consegui baixar a atualização (erro " + (int)resp.StatusCode + ").");
                long total = resp.Content.Headers.ContentLength ?? -1;
                using var src = await resp.Content.ReadAsStreamAsync();
                using var fs = File.Create(dest);
                var buf = new byte[81920];
                long done = 0; int n;
                while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    await fs.WriteAsync(buf, 0, n);
                    done += n;
                    if (total > 0) progress?.Report(done / (double)total);
                }
            }

            // Instalação silenciosa: o instalador fecha o Lumo, troca os arquivos e abre a versão nova.
            var psi = new ProcessStartInfo(dest, "/S /RELAUNCH") { UseShellExecute = true, Verb = "runas" };
            Process.Start(psi);
        }
    }
}

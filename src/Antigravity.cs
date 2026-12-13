// Leitor opcional da cota do Antigravity. É um programa à parte (bin\antigravity.exe): a pílula só lê o arquivo que ele grava.
// Ele roda o agy da própria pessoa com "/quota", que não gasta cota. O agy acessa a rede com o login dele;
// este leitor não toca em credencial. Se algo falhar, não grava nada, e a última leitura boa continua valendo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CotaBarra {
  public static class Antigravity {
    public const string Conta = "antigravity";
    const int LimiteMs = 45000;

    public static string Programa() {
      string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".gemini\bin\agy.exe");
      return File.Exists(p) ? p : null;
    }
    public static string Arquivo() {
      string teste = Environment.GetEnvironmentVariable("COTA_ANTIGRAVITY");   // só para testar
      return !string.IsNullOrEmpty(teste) ? teste : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".cota-barra\antigravity.json");
    }

    // Da resposta do agy para o formato do arquivo do plugin cota. Devolve null se a resposta não serve.
    // O agy diz quanto SOBRA, de 0 a 1; o arquivo guarda quanto foi USADO, de 0 a 100. Grupo sem uso vem sem reset_time.
    public static string Converter(string resposta, long lido) {
      try {
        int ini = resposta == null ? -1 : resposta.IndexOf('{');
        if (ini < 0) return null;
        Dictionary<string, object> r = new JavaScriptSerializer().DeserializeObject(resposta.Substring(ini)) as Dictionary<string, object>;
        if (r == null || !"SUCCESS".Equals(Valor(r, "status"))) return null;
        Dictionary<string, object> dados = Valor(Valor(r, "command") as Dictionary<string, object>, "data") as Dictionary<string, object>;
        object[] grupos = Valor(dados, "groups") as object[];
        if (grupos == null) return null;
        Dictionary<string, Dictionary<string, object>> baldes = new Dictionary<string, Dictionary<string, object>>();
        foreach (object g in grupos) {
          object[] bs = Valor(g as Dictionary<string, object>, "buckets") as object[];
          if (bs == null) continue;
          foreach (object b in bs) {
            Dictionary<string, object> d = b as Dictionary<string, object>;
            string id = Valor(d, "id") as string;
            if (id == null || Valor(d, "remaining_fraction") == null) continue;
            double sobra = Convert.ToDouble(d["remaining_fraction"], CultureInfo.InvariantCulture);
            Dictionary<string, object> l = new Dictionary<string, object>();
            l["percentUsed"] = Math.Round(Math.Min(Math.Max((1 - sobra) * 100, 0), 100), 2);
            l["resetsAt"] = Valor(d, "reset_time");
            l["lido"] = lido;
            baldes[id] = l;
          }
        }
        if (!baldes.ContainsKey("gemini-weekly")) return null;
        Dictionary<string, object> saida = new Dictionary<string, object>();
        saida["ultima:" + Conta] = baldes["gemini-weekly"];
        if (baldes.ContainsKey("gemini-5h")) saida["cinco_horas:" + Conta] = baldes["gemini-5h"];
        if (baldes.ContainsKey("3p-weekly")) saida["claude:" + Conta] = baldes["3p-weekly"];
        if (baldes.ContainsKey("3p-5h")) saida["claude_cinco_horas:" + Conta] = baldes["3p-5h"];
        return new JavaScriptSerializer().Serialize(saida);
      } catch { return null; }
    }
    static object Valor(Dictionary<string, object> d, string chave) { object o; return d != null && d.TryGetValue(chave, out o) ? o : null; }

    public static int Ler() {
      string exe = Programa();
      if (exe == null) return 2;
      ProcessStartInfo i = new ProcessStartInfo(exe, "-p \"/quota\" --output-format json") {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetTempPath()
      };
      string texto;
      using (Process p = Process.Start(i)) {
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        p.StandardInput.Close();   // aberta, o agy pode ficar esperando
        Task<string> saida = p.StandardOutput.ReadToEndAsync();
        p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(LimiteMs)) { try { p.Kill(); } catch { } return 3; }
        if (p.ExitCode != 0 || !saida.Wait(5000)) return 4;
        texto = saida.Result;
      }
      string json = Converter(texto, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
      if (json == null) return 5;
      string destino = Arquivo(), tmp = destino + ".novo";
      Directory.CreateDirectory(Path.GetDirectoryName(destino));
      File.WriteAllText(tmp, json, new UTF8Encoding(false));
      if (File.Exists(destino)) File.Replace(tmp, destino, null); else File.Move(tmp, destino);
      return 0;
    }
  }

#if LEITOR
  static class Programa {
    static int Main() { try { return Antigravity.Ler(); } catch { return 1; } }
  }
#endif
}

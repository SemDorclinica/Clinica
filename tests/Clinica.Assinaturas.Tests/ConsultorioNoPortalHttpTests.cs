using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Clinica.Assinaturas.Tests;

/// <summary>
/// As rotas das telas do Consultório no portal (dez/2026, issue #196), pela porta HTTP de verdade:
/// sem sessão é 401, a médica da demonstração lê cada tela, aplica e cancela uma escala com dois toques e
/// a enfermeira não abre o cadastro de medicamentos.
/// </summary>
public sealed class ConsultorioNoPortalHttpTests
{
    [Fact]
    public async Task Medica_le_as_telas_do_consultorio_e_aplica_escala_uma_vez()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "clinica-consultorio-http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        await File.WriteAllTextAsync(Path.Combine(pasta, "index.html"), "<!doctype html><title>Dados fictícios</title>");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development"); b.UseSetting("Portal:Demo", "true");
            b.UseSetting("ConnectionStrings:Clinica", ""); b.UseSetting("Portal:Interface", pasta);
            b.UseSetting("Portal:BancoDemo", Path.Combine(pasta, "demo.db"));
        });
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        async Task<JsonNode> Get(string path) => JsonNode.Parse(await client.GetStringAsync(path))!;
        async Task Login(string usuario)
        {
            client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
            client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (string?)(await Get("/api/sessao"))["csrf"]);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/entrar", new { login = usuario, senha = "TabletDemo#2026" })).StatusCode);
        }
        try
        {
            foreach (var rota in new[] { "/api/posto/semana", "/api/posto/numeros", "/api/posto/exames", "/api/posto/prontuarios", "/api/posto/medicamentos" })
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(rota)).StatusCode);

            await Login("medica.demo");
            Assert.Equal(7, (await Get("/api/posto/semana"))["dias"]!.AsArray().Count);
            Assert.Equal(8, (await Get("/api/posto/numeros?periodo=semana"))["cartoes"]!.AsArray().Count);
            Assert.NotNull((await Get("/api/posto/exames"))["pedidos"]);
            Assert.NotNull((await Get("/api/posto/prontuarios"))["linhas"]);
            Assert.True((int)(await Get("/api/posto/medicamentos?busca=dipirona"))["total"]! > 0);

            var paciente = (int)(await Get("/api/clinico/dia"))["horarios"]!.AsArray()[0]!["pacienteId"]!;
            Assert.NotNull((await Get($"/api/posto/pacientes/{paciente}/evolucao-dor"))["temCurva"]);
            var avaliacoes = await Get($"/api/posto/pacientes/{paciente}/avaliacoes");
            var codigo = (string)avaliacoes["escolhido"]!;
            var instrumento = avaliacoes["instrumentos"]!.AsArray().First(i => (string?)i!["codigo"] == codigo)!;
            var respostas = instrumento["itens"]!.AsArray().ToDictionary(i => (string)i!["codigo"]!, i => (int)i!["opcoes"]![0]!["valor"]!);
            var pedido = new { idempotencia = Guid.NewGuid(), instrumentoCodigo = codigo, respostas, data = DateOnly.FromDateTime(DateTime.Today), observacoes = (string?)null };
            var primeira = await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes", pedido);
            var segunda = await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes", pedido);
            Assert.Equal(HttpStatusCode.OK, primeira.StatusCode);
            Assert.Equal((int)JsonNode.Parse(await primeira.Content.ReadAsStringAsync())!["id"]!,
                (int)JsonNode.Parse(await segunda.Content.ReadAsStringAsync())!["id"]!);
            var vazia = await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes",
                new { idempotencia = Guid.NewGuid(), instrumentoCodigo = codigo, respostas = new Dictionary<string, int>(), data = DateOnly.FromDateTime(DateTime.Today) });
            Assert.Equal(HttpStatusCode.BadRequest, vazia.StatusCode);

            // Cancelar, como no app: sai da lista (e da curva) e fica guardada; o toque duplo cancela uma vez.
            var id = (int)JsonNode.Parse(await primeira.Content.ReadAsStringAsync())!["id"]!;
            var aplicada = (await Get($"/api/posto/pacientes/{paciente}/avaliacoes"))["aplicadas"]!.AsArray()
                .First(a => (int)a!["linha"]!["avaliacaoId"]! == id)!;
            var cancelar = new { idempotencia = Guid.NewGuid(), versao = (string)aplicada["versao"]!, motivo = "Aplicada no paciente errado (fictício)" };
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes/{id}/cancelar", cancelar)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes/{id}/cancelar", cancelar)).StatusCode);
            Assert.DoesNotContain((await Get($"/api/posto/pacientes/{paciente}/avaliacoes"))["aplicadas"]!.AsArray(),
                a => (int)a!["linha"]!["avaliacaoId"]! == id);
            var semMotivo = await client.PostAsJsonAsync($"/api/posto/pacientes/{paciente}/avaliacoes/{id}/cancelar",
                new { idempotencia = Guid.NewGuid(), versao = (string)aplicada["versao"]!, motivo = "" });
            Assert.NotEqual(HttpStatusCode.OK, semMotivo.StatusCode);

            await Login("enfermagem.demo");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/posto/medicamentos")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/posto/semana")).StatusCode);
        }
        finally
        {
            await factory.DisposeAsync(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(pasta, true);
        }
    }
}

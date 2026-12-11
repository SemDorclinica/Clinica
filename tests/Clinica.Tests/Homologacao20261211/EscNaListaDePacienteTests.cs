using Bunit;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests.Homologacao20261211;

/// <summary>
/// A30 (retestes de 11/12/2026): com a lista de sugestões de paciente aberta dentro de um
/// formulário, o Esc fecha SÓ a lista; o formulário continua aberto. Lista fechada, o Esc
/// seguinte volta a ser do formulário. Dados fictícios.
/// </summary>
public sealed class EscNaListaDePacienteTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly TestContext _ctx = new();

    public EscNaListaDePacienteTests()
    {
        _conn.Open();
        using (var db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options))
        {
            db.Database.EnsureCreated();
            db.Pacientes.Add(new Paciente { Nome = "Paciente Ficticio Esc", Convenio = Convenio.Personalizado, ConvenioCodigo = "particular" });
            db.SaveChanges();
        }

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in _ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            _ctx.Services.Remove(d);
        _ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_conn));
    }

    [Fact]
    public async Task A30_esc_com_a_lista_aberta_fecha_so_a_lista()
    {
        var fechou = 0;
        var modal = _ctx.RenderComponent<Modal>(p => p
            .Add(m => m.Titulo, "Formulário fictício")
            .Add(m => m.AoFechar, EventCallback.Factory.Create(this, () => fechou++))
            .Add(m => m.ChildContent, (RenderFragment)(b =>
            {
                b.OpenComponent<SeletorDePaciente>(0);
                b.CloseComponent();
            })));

        await modal.Find("input.campo").InputAsync(new ChangeEventArgs { Value = "Ficticio Esc" });
        modal.WaitForAssertion(() => modal.FindAll(".seletor-resultados li").Should().ContainSingle(), TimeSpan.FromSeconds(10));

        await modal.Find("input.campo").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });

        modal.FindAll(".seletor-resultados").Should().BeEmpty("o Esc fecha a lista de sugestões");
        fechou.Should().Be(0, "o formulário continua aberto");
        modal.Find("input.campo").GetAttribute("value").Should().Be("Ficticio Esc", "o que foi digitado fica no campo");

        // Lista fechada: o Esc seguinte é do formulário (aqui sem a camada de diálogos, ele fecha).
        await modal.Find("input.campo").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        fechou.Should().Be(1);
    }

    public void Dispose()
    {
        _ctx.Dispose();
        _conn.Dispose();
    }
}

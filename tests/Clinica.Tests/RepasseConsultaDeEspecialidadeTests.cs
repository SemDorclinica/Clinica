using System.Globalization;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// A consulta de especialidade no Repasse (homologação do PR 112, dez/2026, pedido do dono: "em repasse, quando é
/// consulta por especialidade, não está tendo o seletor da especialidade para defini-la"). O valor da consulta de UMA
/// especialidade vale para a consulta daquela especialidade, seja o código "Consulta" ou "Consulta de especialidade"
/// (a acupuntura que a Petrobras fatura como consulta de psiquiatria, geriatria ou ginecologia), e a consulta da
/// especialidade sem valor próprio cai no valor padrão da consulta.
/// </summary>
public sealed class RepasseConsultaDeEspecialidadeTests : IDisposable
{
    private static readonly DateOnly Novembro = new(2026, 11, 1);
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Dia = new(2026, 12, 10);
    private const string Psiquiatria = nameof(Especialidade.Psiquiatria);
    private const string Geriatria = nameof(Especialidade.Geriatria);

    // ============================== a escolha da regra, pura ==============================

    private static int _id;

    private static RegraRepasse Valor(TipoCodigo? tipo, decimal valor, string? convenio = null, string? especialidade = null)
        => new()
        {
            Id = ++_id, ProfissionalId = 1, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor,
            TipoGuia = tipo, ConvenioCodigo = convenio, EspecialidadeCodigo = especialidade, VigenteDe = Dezembro, Ativa = true
        };

    private static decimal? Escolhido(IEnumerable<RegraRepasse> regras, TipoCodigo tipo, string? especialidade, string convenio = "Amil")
        => RegraDoRepasse.EscolherRegra(regras, 1, Dia, [convenio], tipo, nameof(ModalidadeAtendimento.Consulta), especialidade)
            ?.ValorPorAtendimento;

    [Fact]
    public void A_consulta_da_especialidade_X_paga_o_valor_de_X_e_a_sem_regra_propria_cai_no_padrao_da_consulta()
    {
        var regras = new[] { Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria) };

        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(70m);
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(40m, "sem valor próprio, vale o padrão da consulta");
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, null).Should().Be(40m);
        Escolhido(regras, TipoCodigo.Consulta, Psiquiatria).Should().Be(70m, "a especialidade é da consulta, seja qual for o código");
        Escolhido(regras, TipoCodigo.Consulta, null).Should().Be(40m);
        Escolhido(regras, TipoCodigo.Acupuntura, Psiquiatria).Should().BeNull("a especialidade só alcança a consulta");
    }

    [Fact]
    public void A_especialidade_vence_a_excecao_do_convenio_da_consulta_e_a_excecao_dela_vence_o_padrao_dela()
    {
        var regras = new List<RegraRepasse>
        {
            Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.Consulta, 65m, "Amil"),
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria)
        };
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(70m, "é o valor que a grade mostra para a psiquiatria");
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(65m, "sem valor próprio, a exceção da consulta na Amil");

        regras.Add(Valor(TipoCodigo.ConsultaEspecialidade, 75m, "Amil", Psiquiatria));
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria).Should().Be(75m);
        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Psiquiatria, "Petrobras").Should().Be(70m);
    }

    [Fact]
    public void A_consulta_de_especialidade_gravada_antes_do_seletor_continua_valendo_so_para_ela()
    {
        var regras = new[] { Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.ConsultaEspecialidade, 60m) };

        Escolhido(regras, TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(60m, "a regra própria do tipo vence a da consulta");
        Escolhido(regras, TipoCodigo.Consulta, Geriatria).Should().Be(40m, "e não alcança a consulta comum, como antes");
    }

    [Fact]
    public void A_regra_sem_tipo_continua_perdendo_para_a_do_tipo_e_a_do_convenio_como_sempre()
    {
        var geral = Valor(null, 30m);
        var doConvenio = Valor(null, 50m, "Amil");
        var daConsulta = Valor(TipoCodigo.Consulta, 40m);

        Escolhido([geral, daConsulta], TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(40m,
            "a consulta alcança a consulta de especialidade acima da regra sem tipo");
        Escolhido([doConvenio, daConsulta], TipoCodigo.ConsultaEspecialidade, Geriatria).Should().Be(50m,
            "a regra do convênio, sem tipo, pesa mais que a consulta alcançando a de especialidade");
        Escolhido([geral, daConsulta], TipoCodigo.Acupuntura, null).Should().Be(30m, "a consulta não alcança outro tipo");
    }

    [Fact]
    public void A_especialidade_do_codigo_vem_do_codigo_e_sem_ela_da_consulta_no_atendimento()
    {
        var atendimento = new Atendimento { EspecialidadeConsulta = Especialidade.Geriatria };
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento
        {
            Tipo = TipoCodigo.ConsultaEspecialidade, Especialidade = Especialidade.Psiquiatria, Atendimento = atendimento
        }).Should().Be(Psiquiatria);
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento { Tipo = TipoCodigo.Consulta, Atendimento = atendimento })
            .Should().Be(Geriatria);
        RegraDoRepasse.EspecialidadeDoCodigo(new CodigoFaturamento { Tipo = TipoCodigo.Acupuntura, Atendimento = atendimento })
            .Should().BeNull();
        new RegraRepasse
        {
            Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 70m, TipoGuia = TipoCodigo.ConsultaEspecialidade,
            EspecialidadeCodigo = Psiquiatria
        }.Descricao.Should().Be("R$ 70,00 por consulta de psiquiatria");
    }

    // ============================== a grade e o seletor ==============================

    private static T SobInvariante<T>(Func<T> f)
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return f();
        }
        finally { CultureInfo.CurrentCulture = anterior; }
    }

    [Fact]
    public void A_celula_da_consulta_mostra_o_padrao_e_as_especialidades_com_valor_proprio()
    {
        var regras = new[]
        {
            Valor(TipoCodigo.Consulta, 40m), Valor(TipoCodigo.Consulta, 65m, "Amil"),
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 62m, especialidade: Geriatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 66m, "Petrobras", Geriatria)
        };
        var lucas = new Profissional { Id = 1, Nome = "Dr. Lucas", Ordem = 1 };

        var consulta = SobInvariante(() => ValoresDoRepasseNaTela.Montar([lucas], regras, Dezembro)).Single()
            .Celulas.Single(c => c.Tipo == TipoCodigo.Consulta);

        SobInvariante(() => consulta.Texto).Should().Be("40,00", "o valor da especialidade não toma o lugar do padrão");
        consulta.Selo.Should().Be("+1 convênio", "a exceção da geriatria é da geriatria, não da consulta");
        SobInvariante(() => consulta.TextoDasEspecialidades).Should().Be("Geriatria 62,00 +1 convênio · Psiquiatria 70,00");
        SobInvariante(() => ValoresDoRepasseNaTela.NomeDoBotao("Dr. Lucas", consulta))
            .Should().Be("Dr. Lucas · Consulta: 40,00 por atendimento, +1 convênio, 2 especialidades com valor próprio");
        SobInvariante(() => ValoresDoRepasseNaTela.NomeDoBotao("Dr. Lucas", consulta.DasEspecialidades[1]))
            .Should().Be("Dr. Lucas · Consulta de especialidade, Psiquiatria: 70,00 por atendimento");

        var geriatria = ValoresDoRepasseNaTela.Celula(regras, TipoCodigo.ConsultaEspecialidade, especialidade: Geriatria);
        geriatria.Valor.Should().Be(62m);
        geriatria.Excecoes.Single().Valor.Should().Be(66m);
        ValoresDoRepasseNaTela.Celula(regras, TipoCodigo.ConsultaEspecialidade).Valor.Should().BeNull("sem a especialidade, nada");
    }

    [Fact]
    public void O_seletor_lista_as_especialidades_ativas_do_catalogo_com_o_valor_e_a_de_antes_do_seletor()
    {
        var regras = new[]
        {
            Valor(TipoCodigo.ConsultaEspecialidade, 70m, especialidade: Psiquiatria),
            Valor(TipoCodigo.ConsultaEspecialidade, 55m, especialidade: "Neurocirurgia"),
            Valor(TipoCodigo.ConsultaEspecialidade, 60m)
        };
        var catalogo = new[]
        {
            (Psiquiatria, "Psiquiatria", true), (Geriatria, "Geriatria", true), ("Neurocirurgia", "Neurocirurgia", false),
            ("Pediatria", "Pediatria", false)
        };

        var opcoes = SobInvariante(() => ValoresDoRepasseNaTela.OpcoesDeEspecialidade(catalogo, regras));

        opcoes.Select(o => o.Codigo).Should().Equal(Geriatria, "Neurocirurgia", Psiquiatria, ValoresDoRepasseNaTela.CodigoQualquerEspecialidade);
        opcoes.Select(o => o.Nome).Should().Equal(
            "Geriatria", "Neurocirurgia (desativada) (55,00)", "Psiquiatria (70,00)", "Qualquer especialidade (valor de antes do seletor) (60,00)");
    }

    // ============================== gravar e apurar ==============================

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private readonly int _profissional;

    public RepasseConsultaDeEspecialidadeTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
        var pro = new Profissional { Nome = "Dr. Lucas Teste", RegistroConselho = "CRM-RJ 2" };
        _db.Add(pro);
        _db.SaveChanges();
        _profissional = pro.Id;
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<List<RegraRepasse>> RegrasAsync() => _db.RegrasRepasse.AsNoTracking().OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Salvar_a_consulta_de_especialidade_grava_a_especialidade_do_catalogo_e_sem_ela_recusa()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Dia, "gerente", "psiquiatria");

        var r = (await RegrasAsync()).Single();
        r.TipoGuia.Should().Be(TipoCodigo.ConsultaEspecialidade);
        r.EspecialidadeCodigo.Should().Be(Psiquiatria, "o código como o catálogo o escreve");
        r.ConvenioCodigo.Should().BeNull();
        r.VigenteDe.Should().Be(Dezembro);

        var semEspecialidade = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 60m, Dia, "gerente");
        await semEspecialidade.Should().ThrowAsync<InvalidOperationException>().WithMessage(ValoresDoRepasseNaTela.MensagemSemEspecialidade);
        var foraDoCatalogo = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 60m, Dia, "gerente", "Inventada");
        await foraDoCatalogo.Should().ThrowAsync<InvalidOperationException>().WithMessage("*não está no cadastro de especialidades*");
        var naAcupuntura = () => _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 60m, Dia, "gerente", Psiquiatria);
        await naAcupuntura.Should().ThrowAsync<InvalidOperationException>().WithMessage("*só vale para a consulta*");
        (await RegrasAsync()).Should().HaveCount(1);
    }

    [Fact]
    public async Task Mudar_e_tirar_o_valor_da_especialidade_mexe_so_nela_e_guarda_a_especialidade_no_reajuste()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Novembro, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Novembro, "gerente", Psiquiatria);
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 62m, Novembro, "gerente", Geriatria);

        // Dezembro: a psiquiatria sobe para 75 (reajuste: novembro continua 70).
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 75m, Dezembro, "gerente", Psiquiatria);
        var regras = await RegrasAsync();
        regras.Single(r => r.ValorPorAtendimento == 70m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.ValorPorAtendimento == 75m).EspecialidadeCodigo.Should().Be(Psiquiatria, "o reajuste não perde a especialidade");
        regras.Single(r => r.ValorPorAtendimento == 62m).VigenteAte.Should().BeNull("a geriatria não mudou");
        regras.Single(r => r.ValorPorAtendimento == 40m).VigenteAte.Should().BeNull("a consulta não mudou");

        // Tirar a geriatria em dezembro: só ela encerra.
        await _repasses.RemoverValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, Dezembro, "gerente", Geriatria);
        regras = await RegrasAsync();
        regras.Single(r => r.ValorPorAtendimento == 62m).VigenteAte.Should().Be(new DateOnly(2026, 11, 30));
        regras.Single(r => r.ValorPorAtendimento == 75m).VigenteAte.Should().BeNull();
        regras.Single(r => r.ValorPorAtendimento == 40m).VigenteAte.Should().BeNull();
    }

    [Fact]
    public async Task Repasse_do_mes_aplica_o_valor_da_especialidade_e_a_sem_valor_proprio_segue_a_consulta()
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Consulta, null, 40m, Dia, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.ConsultaEspecialidade, null, 70m, Dia, "gerente", Psiquiatria);
        await SessaoDeConvenioAsync("Petrobras", Convenio.Petrobras, TipoCodigo.ConsultaEspecialidade, Especialidade.Psiquiatria);
        await SessaoDeConvenioAsync("Petrobras", Convenio.Petrobras, TipoCodigo.ConsultaEspecialidade, Especialidade.Ginecologia);
        await SessaoDeConvenioAsync("Amil", Convenio.Amil, TipoCodigo.Consulta, null, Especialidade.Psiquiatria);
        await ConsultaParticularAsync(Especialidade.Psiquiatria, pago: 300m);

        var itens = (await _repasses.DoMesAsync(Dezembro)).Single().Itens;

        var petrobras = itens.Where(i => i.TipoCodigo == TipoCodigo.ConsultaEspecialidade).ToList();
        petrobras.Single(i => i.Valor == 70m).Tipo.Should().Be("Consulta de especialidade · Psiquiatria",
            "o demonstrativo mostra por que o valor é outro");
        petrobras.Single(i => i.Valor == 40m).Tipo.Should().Be("Consulta de especialidade",
            "a ginecologia não tem valor próprio e segue a consulta");
        itens.Single(i => i.ConvenioCodigo == "Amil").Valor.Should().Be(70m, "a consulta comum de psiquiatria também é de psiquiatria");
        var particular = itens.Single(i => i.ConvenioCodigo == RegraDoRepasse.CodigoParticular);
        particular.Valor.Should().Be(70m, "o valor padrão vale para todos os convênios e o particular");
        particular.Regra.Should().Be("R$ 70,00 por consulta de psiquiatria");
        itens.Sum(i => i.Valor).Should().Be(250m);
    }

    private async Task SessaoDeConvenioAsync(string codigo, Convenio familia, TipoCodigo tipo, Especialidade? doCodigo,
        Especialidade? doAtendimento = null)
    {
        var paciente = new Paciente { Nome = $"Paciente {codigo} {tipo} {doCodigo}", Convenio = familia, ConvenioCodigo = codigo, Sexo = Sexo.Feminino };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var modalidade = tipo is TipoCodigo.Consulta ? ModalidadeAtendimento.Consulta : ModalidadeAtendimento.AcupunturaSimples;
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = modalidade, RealizadoEm = Dia.ToDateTime(new TimeOnly(9, 30)),
            EspecialidadeConsulta = doAtendimento
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro, Especialidade = doCodigo,
            EspecialidadeCodigo = doCodigo?.ToString(), DataPrevistaFaturamento = Dia, Status = StatusCodigo.Baixado, DataBaixa = Dia
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado, ModalidadePrevista = modalidade
        });
        await _db.SaveChangesAsync();
    }

    private async Task ConsultaParticularAsync(Especialidade especialidade, decimal pago)
    {
        var paciente = new Paciente
        {
            Nome = "Paciente particular da consulta", Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado,
            ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = ModalidadeAtendimento.Consulta, EspecialidadeConsulta = especialidade,
            RealizadoEm = Dia.ToDateTime(new TimeOnly(11, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        _db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Consulta, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = Dia, Status = StatusCodigo.NaoAplicavel
        });
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(11, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.Consulta
        });
        _db.Lancamentos.Add(new LancamentoFinanceiro
        {
            Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = pago, Data = Dia, DataPagamento = Dia,
            Descricao = "Consulta particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
        });
        await _db.SaveChangesAsync();
    }
}

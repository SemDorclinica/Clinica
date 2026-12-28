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
/// A sessão PARTICULAR dupla paga as duas regras (decisão do Lucas em 21/12/2026). Na homologação, a particular
/// "Acupuntura + eletroacupuntura" de R$ 220 pagava só os R$ 80 da acupuntura, e a "BSV + acupuntura" de R$ 520
/// só os R$ 150 do BSV, quando a mesma sessão de convênio gera dois códigos e paga R$ 80 + R$ 30. Agora, com a
/// regra de valor fixo, o segundo componente também paga — só pela regra escrita para o tipo dele. O percentual
/// continua uma regra só: o dinheiro que entrou é um só.
/// </summary>
public sealed class RepasseSessaoDuplaParticularTests : IDisposable
{
    private static readonly DateOnly Dezembro = new(2026, 12, 1);
    private static readonly DateOnly Dia = new(2026, 12, 10);

    private readonly SqliteConnection _conn;
    private readonly ClinicaDbContext _db;
    private readonly RepasseService _repasses;
    private readonly int _profissional;

    public RepasseSessaoDuplaParticularTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _db = new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _repasses = new RepasseService(new ClinicaRepositorio(_db));
        var pro = new Profissional { Nome = "Dr. Lucas Teste", RegistroConselho = "CRM-RJ 3" };
        _db.Add(pro);
        _db.SaveChanges();
        _profissional = pro.Id;
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    /// <summary>Os valores da grade da homologação: BSV 150, acupuntura 80, eletro 30.</summary>
    private async Task GradeAsync(bool comEletro = true)
    {
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Bsv, null, 150m, Dia, "gerente");
        await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Acupuntura, null, 80m, Dia, "gerente");
        if (comEletro)
            await _repasses.DefinirValorAsync(_profissional, TipoCodigo.Eletroacupuntura, null, 30m, Dia, "gerente");
    }

    [Fact]
    public async Task Acupuntura_com_eletro_particular_paga_a_acupuntura_e_a_eletro()
    {
        await GradeAsync();
        await SessaoParticularAsync(ModalidadeAtendimento.AcupunturaComEletro, pago: 220m);

        var linha = (await _repasses.DoMesAsync(Dezembro)).Single();
        var item = linha.Itens.Single();
        item.Valor.Should().Be(110m, "R$ 80 da acupuntura + R$ 30 da eletro, como a mesma sessão no convênio");
        item.Base.Should().Be(220m);
        item.Regra.Should().Match("R$*80,00 por acupuntura + R$*30,00 por eletroacupuntura");
        item.PartesGravadas.Sum(p => p.Valor).Should().Be(item.Valor, "a apuração grava a soma das partes");
        linha.Calculado.Should().Be(110m);
    }

    [Fact]
    public async Task Bsv_com_acupuntura_particular_paga_o_bsv_e_a_acupuntura()
    {
        await GradeAsync();
        await SessaoParticularAsync(ModalidadeAtendimento.BsvComAcupuntura, pago: 520m);

        var item = (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single();
        item.Valor.Should().Be(230m, "R$ 150 do BSV + R$ 80 da acupuntura");
        item.Regra.Should().Match("R$*150,00 por BSV + R$*80,00 por acupuntura");
        item.PartesGravadas.Sum(p => p.Valor).Should().Be(230m);
    }

    [Fact]
    public async Task Sem_regra_da_eletro_paga_so_a_acupuntura()
    {
        await GradeAsync(comEletro: false);
        await SessaoParticularAsync(ModalidadeAtendimento.AcupunturaComEletro, pago: 220m);

        var item = (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single();
        item.Valor.Should().Be(80m, "sem valor da eletro na grade, nada entra pelo segundo componente");
        item.Regra.Should().Match("R$*80,00 por acupuntura");
    }

    [Fact]
    public async Task Percentual_continua_uma_regra_so()
    {
        await GradeAsync();
        // A regra escrita para o particular vence o padrão da grade; sendo percentual, não soma a eletro.
        await _repasses.SalvarRegraAsync(new RegraRepasse
        {
            ProfissionalId = _profissional, Base = BaseRepasse.PercentualDaReceita, Percentual = 35m, Ativa = true,
            ConvenioCodigo = RegraDoRepasse.CodigoParticular, VigenteDe = Dezembro
        }, "teste");
        await SessaoParticularAsync(ModalidadeAtendimento.AcupunturaComEletro, pago: 220m);

        var item = (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single();
        item.Valor.Should().Be(77m, "35% dos R$ 220 que entraram, uma vez só");
        item.Regra.Should().Be("35% da receita");
    }

    [Fact]
    public async Task Sessao_de_pacote_dupla_tambem_soma_as_duas_regras()
    {
        await GradeAsync();
        var sessao = await SessaoParticularAsync(ModalidadeAtendimento.AcupunturaComEletro, pago: null);
        var pacote = new PacotePaciente
        {
            PacienteId = sessao.PacienteId, Nome = "Pacote 10 sessões", Tipo = TipoPacote.Sessoes, SessoesContratadas = 10,
            Valor = 1000m, DataCompra = Dezembro
        };
        _db.PacotesPaciente.Add(pacote);
        await _db.SaveChangesAsync();
        _db.ConsumosPacote.Add(new ConsumoPacote { PacotePacienteId = pacote.Id, Data = Dia, AtendimentoId = sessao.Id });
        await _db.SaveChangesAsync();

        var item = (await _repasses.DoMesAsync(Dezembro)).Single().Itens.Single();
        item.Nota.Should().Be(ContaDoRepasseDoMes.NotaSessaoDePacote);
        item.Valor.Should().Be(110m);
        item.PartesGravadas.Should().ContainSingle().Which.Valor.Should().Be(110m);
    }

    [Fact]
    public async Task Apurar_grava_a_soma_das_duas_regras()
    {
        await GradeAsync();
        await SessaoParticularAsync(ModalidadeAtendimento.AcupunturaComEletro, pago: 220m);

        var apurado = await _repasses.ApurarDoMesAsync(_profissional, Dezembro, "teste");

        apurado.Valor.Should().Be(110m);
        var gravados = await _db.ItensRepasseApurado.AsNoTracking().Where(i => i.RepasseApuradoId == apurado.Id).ToListAsync();
        gravados.Sum(i => i.Valor).Should().Be(110m);
        apurado.RegraDescricao.Should().Match("*por acupuntura + *por eletroacupuntura");
    }

    [Fact]
    public void Regra_sem_tipo_nunca_entra_pela_segunda_vez()
    {
        // Só a regra geral de valor fixo: ela paga a sessão, e não paga de novo pelo segundo componente.
        var geral = new RegraRepasse
        {
            Id = 1, ProfissionalId = 7, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 50m, Ativa = true
        };
        var regra = RegraDoRepasse.EscolherRegraDaSessaoParticular([geral], 7, Dia, [RegraDoRepasse.CodigoParticular],
            ModalidadeAtendimento.AcupunturaComEletro, nameof(ModalidadeAtendimento.AcupunturaComEletro));

        regra!.Principal.Should().BeSameAs(geral);
        regra.DoSegundoComponente.Should().BeNull();
        regra.Valor(220m, fixoJaPagoNaSessao: false).Should().Be(50m);
    }

    [Fact]
    public void Eletro_de_percentual_nao_soma_e_o_fixo_ja_pago_zera_as_duas()
    {
        var acupuntura = new RegraRepasse
        {
            Id = 1, ProfissionalId = 7, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 80m,
            TipoGuia = TipoCodigo.Acupuntura, Ativa = true
        };
        var eletroPercentual = new RegraRepasse
        {
            Id = 2, ProfissionalId = 7, Base = BaseRepasse.PercentualDaReceita, Percentual = 10m,
            TipoGuia = TipoCodigo.Eletroacupuntura, Ativa = true
        };
        var modalidade = nameof(ModalidadeAtendimento.AcupunturaComEletro);
        RegraDoRepasse.EscolherRegraDaSessaoParticular([acupuntura, eletroPercentual], 7, Dia,
                [RegraDoRepasse.CodigoParticular], ModalidadeAtendimento.AcupunturaComEletro, modalidade)!
            .DoSegundoComponente.Should().BeNull("só a regra de valor fixo do segundo componente soma");

        var eletro = new RegraRepasse
        {
            Id = 3, ProfissionalId = 7, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 30m,
            TipoGuia = TipoCodigo.Eletroacupuntura, Ativa = true
        };
        var dupla = RegraDoRepasse.EscolherRegraDaSessaoParticular([acupuntura, eletro], 7, Dia,
            [RegraDoRepasse.CodigoParticular], ModalidadeAtendimento.AcupunturaComEletro, modalidade)!;
        dupla.Valor(220m, fixoJaPagoNaSessao: false).Should().Be(110m);
        dupla.Valor(220m, fixoJaPagoNaSessao: true).Should().Be(0m, "o fixo é pago uma vez por sessão");

        // A modalidade simples não tem segundo componente.
        RegraDoRepasse.EscolherRegraDaSessaoParticular([acupuntura, eletro], 7, Dia,
                [RegraDoRepasse.CodigoParticular], ModalidadeAtendimento.AcupunturaSimples, nameof(ModalidadeAtendimento.AcupunturaSimples))!
            .DoSegundoComponente.Should().BeNull();
    }

    /// <summary>
    /// Uma sessão particular REALIZADA na modalidade dada, como o balcão a grava: os códigos não aplicáveis e,
    /// se pedido, o recebimento.
    /// </summary>
    private async Task<Atendimento> SessaoParticularAsync(ModalidadeAtendimento modalidade, decimal? pago)
    {
        var paciente = new Paciente
        {
            Nome = $"Paciente {modalidade}", Sexo = Sexo.Feminino, Convenio = Convenio.Personalizado,
            ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        _db.Pacientes.Add(paciente);
        await _db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = Dia, Modalidade = modalidade, RealizadoEm = Dia.ToDateTime(new TimeOnly(10, 30))
        };
        _db.Atendimentos.Add(atendimento);
        await _db.SaveChangesAsync();
        var ordem = OrdemCodigo.Primeiro;
        foreach (var tipo in AtendimentoDoBalcaoNaTela.OpcoesPrimeiroCodigo(modalidade))
        {
            _db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = ordem,
                DataPrevistaFaturamento = Dia, Status = StatusCodigo.NaoAplicavel
            });
            ordem = OrdemCodigo.Segundo;
        }
        _db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = _profissional, AtendimentoId = atendimento.Id,
            DataHora = Dia.ToDateTime(new TimeOnly(10, 0)), Status = StatusAgendamento.Realizado, ModalidadePrevista = modalidade
        });
        if (pago is { } valor)
            _db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = Dia, DataPagamento = Dia,
                Descricao = "Sessão particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
            });
        await _db.SaveChangesAsync();
        return atendimento;
    }
}

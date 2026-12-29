using Bunit;
using Clinica.Application;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Infrastructure;
using Clinica.Ui.Blazor.Componentes;
using Clinica.Ui.Blazor.Hospedagem;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinica.Tests;

/// <summary>
/// Homologação do PR 108, Gestão › Convênios clicada de verdade (bUnit, sobre os serviços do app e as
/// sementes da prévia), afirmando o BANCO. D67: o Registrar pagamento abria com a caixa Convênio em branco
/// e gravava o pagamento no texto "_convenioDoPagamento", que não é convênio nenhum. D82 e D83 (o atalho
/// Cadastrar regra gravava "_preConvenio" e começava a vigência hoje) viraram os testes da grade de valores do Repasse. D110: a
/// Rentabilidade parava a sessão na segunda pintura quando dois códigos tinham o mesmo nome. D98: o Repasse
/// do mês não dizia as sessões de convênio sem preço, e o fechamento as lançava com R$ 0,00 calado. D94: a sessão
/// particular atendida e não paga sumia do Repasse do mês.
/// </summary>
[Collection(ColecaoDiagnostico.Nome)]
public sealed class ConveniosDaGestaoBlazorTests : IClassFixture<BancoDasTelas>, IDisposable
{
    private static readonly TimeSpan Prazo = TimeSpan.FromSeconds(20);
    private readonly BancoDasTelas _banco;

    public ConveniosDaGestaoBlazorTests(BancoDasTelas banco)
    {
        _banco = banco;
        var ptBr = new System.Globalization.CultureInfo("pt-BR");
        System.Globalization.CultureInfo.CurrentCulture = ptBr;
        System.Globalization.CultureInfo.CurrentUICulture = ptBr;
        new SessaoUsuario().Entrar(banco.Gerente);
    }

    public void Dispose() => new SessaoUsuario().Entrar(new UsuarioSistema());

    [Fact]
    public async Task D67_pela_linha_a_caixa_vem_com_o_convenio_da_linha_e_o_pagamento_entra_nele()
    {
        await AtendimentoDeHojeAsync("Petrobras", Convenio.Petrobras);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.Demonstrativos)));
        Assentar(tela);

        var linhas = LinhasDosConvenios(tela).Count;
        Assert.True(linhas > 0, "o mês tem atendimento de convênio");
        var gravou = false;
        for (var i = 0; i < linhas; i++)
        {
            var linha = LinhasDosConvenios(tela)[i];
            var nome = linha.QuerySelector("span.principal")!.TextContent.Trim();
            linha.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Registrar").Click();
            Assentar(tela);
            var escolhida = Assert.Single(tela.FindAll("select[aria-label='Convênio'] option[selected]"));
            Assert.Equal(nome, escolhida.TextContent.Trim());
            if (escolhida.GetAttribute("value") != "Petrobras")
            {
                tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Cancelar").Click();
                Assentar(tela);
                continue;
            }

            // Salvar sem mexer na caixa grava o convênio da linha.
            tela.Find("input[aria-label='Valor que entrou']").Input("321,09");
            tela.Find("input[aria-label='Referência']").Change("D67-linha");
            tela.Find(".modal-rodape button.botao.primario").Click();
            Esperar(() => tela.FindAll(".modal").Count == 0);
            Assentar(tela);
            gravou = true;
        }
        Assert.True(gravou, "a linha da Petrobras está no mês");

        Esperar(() => { using var leitura = Db(); return leitura.Lancamentos.Any(l => l.DocumentoReferencia == "D67-linha"); });
        using var db = Db();
        var lancado = db.Lancamentos.Single(l => l.DocumentoReferencia == "D67-linha");
        Assert.Equal("Petrobras", lancado.ConvenioCodigo);
        Assert.Equal(FormaPagamento.Convenio, lancado.FormaPagamento);
        Assert.Equal(321.09m, lancado.Valor);
        Assert.False(db.Lancamentos.Any(l => l.ConvenioCodigo == "_convenioDoPagamento"));
    }

    [Fact]
    public async Task D67_pelo_topo_sem_escolher_o_convenio_a_gravacao_e_recusada()
    {
        await AtendimentoDeHojeAsync("Petrobras", Convenio.Petrobras);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.Demonstrativos)));
        Assentar(tela);

        tela.FindAll("button").Single(b => b.TextContent.Trim() == "Registrar pagamento").Click();
        Assentar(tela);
        var escolhida = Assert.Single(tela.FindAll("select[aria-label='Convênio'] option[selected]"));
        Assert.Equal("", escolhida.GetAttribute("value"));
        tela.Find("input[aria-label='Valor que entrou']").Input("55,55");
        tela.Find("input[aria-label='Referência']").Change("D67-topo");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.Markup.Contains("Escolha o convênio que pagou."));

        using var db = Db();
        Assert.False(db.Lancamentos.Any(l => l.DocumentoReferencia == "D67-topo"));
        Assert.False(db.Lancamentos.Any(l => l.ConvenioCodigo == "_convenioDoPagamento"));
    }

    [Fact]
    public async Task A_receber_o_que_o_convenio_pagou_a_menos_fica_em_aberto_ate_marcar_a_glosa_na_linha()
    {
        for (var i = 0; i < 2; i++) await AtendimentoDeHojeAsync("Amil", Convenio.Amil);
        using (var db = Db())
        {
            // O preço que a tabela precisa ter, se as sementes não o trouxerem.
            if (!db.PrecosConvenio.Any(x => x.ConvenioCodigo == "Amil" && x.Tipo == TipoCodigo.Acupuntura && x.Ativo))
            {
                db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = "Amil", Tipo = TipoCodigo.Acupuntura, Valor = 100m });
                await db.SaveChangesAsync();
            }
        }
        using var ctx = Contexto();
        // Com prazo cadastrado: sem ele, e com o mês correndo, o pagamento parcial não é "pagou menos".
        using (var escopo = ctx.Services.CreateScope())
            await escopo.ServiceProvider.GetRequiredService<ParametrosService>().DefinirPrazoDePagamentoAsync("Amil", 30, "Atendimento");
        var antes = await LinhaDaAmilAsync(ctx);
        Assert.True(antes.Aberto > 10m, "a Amil tem o que receber no mês");

        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ConveniosAReceber)));
        Assentar(tela);
        tela.FindAll("section[aria-label='Convênios do mês'] button").Single(b => b.GetAttribute("aria-label") == $"Registrar pagamento de {antes.Convenio}").Click();
        Assentar(tela);
        // O valor já vem com o que falta receber; o convênio pagou dez a menos.
        Assert.Equal(Formato.ParaCampo(antes.Aberto), tela.Find(".modal input[aria-label='Valor que entrou']").GetAttribute("value"));
        Assert.Empty(tela.FindAll(".modal section[aria-label='Diferença']"));
        tela.Find(".modal input[aria-label='Valor que entrou']").Input((antes.Aberto - 10m).ToString("0.00", new System.Globalization.CultureInfo("pt-BR")));
        tela.Find(".modal input[aria-label='Referência']").Change("AREC-1");
        Assert.Single(tela.FindAll(".modal section[aria-label='Diferença']"));
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        var pagouMenos = await LinhaDaAmilAsync(ctx);
        Assert.Equal((Clinica.Application.Modelos.SituacaoDoAReceber.PagouMenos, 10m), (pagouMenos.Situacao, pagouMenos.Aberto));
        int lancamentos;
        using (var db = Db())
        {
            Assert.Equal(antes.Aberto - 10m, db.Lancamentos.Single(l => l.DocumentoReferencia == "AREC-1").Valor);
            lancamentos = db.Lancamentos.Count();
        }

        // A glosa, na linha aberta: sai do a receber e não lança nada.
        tela.FindAll("section[aria-label='Convênios do mês'] button").Single(b => b.GetAttribute("aria-label") == $"Ver os atendimentos e pagamentos de {antes.Convenio}").Click();
        Assentar(tela);
        tela.FindAll(".receber-diferenca input[type=radio]")[1].Change(true);
        tela.Find(".receber-diferenca input[aria-label='Motivo da diferença']").Input("sessão negada");
        tela.FindAll(".receber-diferenca button").Single(b => b.TextContent.Trim() == "Confirmar").Click();
        Esperar(() => tela.FindAll(".receber-diferenca").Count == 0);
        Assentar(tela);

        var glosada = await LinhaDaAmilAsync(ctx);
        Assert.Equal((Clinica.Application.Modelos.SituacaoDoAReceber.Encerrado, 0m, 10m), (glosada.Situacao, glosada.Aberto, glosada.Baixado));
        Assert.Contains("sessão negada", tela.Markup);
        using var depois = Db();
        Assert.Equal(lancamentos, depois.Lancamentos.Count());
    }

    private static async Task<Clinica.Application.Modelos.LinhaDoAReceber> LinhaDaAmilAsync(TestContext ctx)
    {
        using var escopo = ctx.Services.CreateScope();
        var hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());
        var painel = await escopo.ServiceProvider.GetRequiredService<ConveniosAReceberService>().PainelAsync(hoje, hoje);
        return painel.DoMes.Single(l => l.ConvenioCodigo == "Amil");
    }

    [Fact]
    public async Task Profissionais_a_sala_filtra_a_lista_e_o_resumo_do_repasse_leva_aos_valores()
    {
        using (var db = Db())
        {
            var sala = new Sala { Nome = "Sala do filtro" };
            var dela = new Profissional { Nome = "Dra. Filtro Da Sala" };
            var paciente = new Paciente { Nome = $"Paciente {Guid.NewGuid():N}", Convenio = Convenio.Amil, ConvenioCodigo = "Amil" };
            db.AddRange(sala, dela, paciente);
            await db.SaveChangesAsync();
            db.Add(new Agendamento { PacienteId = paciente.Id, ProfissionalId = dela.Id, SalaId = sala.Id, DataHora = Hoje.ToDateTime(new TimeOnly(9, 0)), DuracaoMinutos = 30 });
            await db.SaveChangesAsync();
        }
        using var ctx = Contexto();
        var host = (HostMudo)ctx.Services.GetRequiredService<IHostDaTela>();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ProfissionaisDaClinica)));
        Assentar(tela);
        IReadOnlyList<AngleSharp.Dom.IElement> Linhas() => tela.FindAll("section[aria-label='Profissionais'] tbody tr").ToList();
        Assert.True(Linhas().Count > 1, "sem filtro, a equipe inteira");

        var opcao = tela.FindAll("select[aria-label='Sala'] option").Single(o => o.TextContent.Trim() == "Sala do filtro");
        tela.Find("select[aria-label='Sala']").Change(opcao.GetAttribute("value"));
        Assentar(tela);
        var linha = Assert.Single(Linhas());
        Assert.Contains("Dra. Filtro Da Sala", linha.TextContent);

        linha.QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "sem valor").Click();
        Assert.Equal("valores-do-repasse", Assert.Single(host.Navegacoes));
    }

    [Fact]
    public async Task Grade_o_valor_padrao_da_celula_vale_para_todos_os_convenios_desde_o_dia_1o()
    {
        // Dez/2026: a tabela de regras saiu; o valor mora na célula da grade (médico × tipo). Herda do D82 que nada
        // grava texto de variável como convênio, e do D83 que o valor alcança as sessões do mês que pediram por ele.
        var medico = await SessoesSemRegraAsync("Dr. Grade Padrao", "Amil", Convenio.Amil, TipoCodigo.Consulta, Hoje);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ValoresDoRepasse)));
        Assentar(tela);

        var celula = CelulaDe(tela, medico, "Consulta");
        Assert.Contains("falta", celula.ClassList);
        celula.Click();
        Assentar(tela);
        tela.Find(".modal input[aria-label='Valor padrão']").Input("65,00");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        using var db = Db();
        var regra = db.RegrasRepasse.Single(r => r.ProfissionalId == medico.Id);
        Assert.Null(regra.ConvenioCodigo);
        Assert.Equal(TipoCodigo.Consulta, regra.TipoGuia);
        Assert.Equal(BaseRepasse.ValorPorAtendimento, regra.Base);
        Assert.Equal(65m, regra.ValorPorAtendimento);
        Assert.Equal(new DateOnly(Hoje.Year, Hoje.Month, 1), regra.VigenteDe);
        Assert.False(db.RegrasRepasse.Any(r => r.ConvenioCodigo != null && r.ConvenioCodigo.StartsWith("_")));
        Assert.DoesNotContain("falta", CelulaDe(tela, medico, "Consulta").ClassList);
        Assert.Contains("65,00", CelulaDe(tela, medico, "Consulta").TextContent);
    }

    [Fact]
    public async Task Grade_a_excecao_por_convenio_grava_o_convenio_e_tira_a_falta_da_celula()
    {
        var primeira = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var medico = await SessoesSemRegraAsync("Dra. Grade Excecao", "Amil", Convenio.Amil, TipoCodigo.Consulta, primeira, Hoje);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ValoresDoRepasse)));
        Assentar(tela);

        CelulaDe(tela, medico, "Consulta").Click();
        Assentar(tela);
        tela.FindAll(".modal button").Single(b => b.TextContent.Contains("Valor diferente por convênio")).Click();
        tela.Find(".modal select[aria-label='Convênio da exceção']").Change("Amil");
        tela.Find(".modal input[aria-label='Valor da exceção']").Input("70,00");
        tela.FindAll(".modal button").Single(b => b.TextContent.Trim() == "Adicionar").Click();
        // A exceção entrou na lista (o campo dela e o da próxima exceção).
        Assert.Equal(2, tela.FindAll(".modal .repasse-excecao input").Count);
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        using var db = Db();
        var regra = db.RegrasRepasse.Single(r => r.ProfissionalId == medico.Id);
        Assert.Equal("Amil", regra.ConvenioCodigo);
        Assert.Equal(TipoCodigo.Consulta, regra.TipoGuia);
        Assert.Equal(70m, regra.ValorPorAtendimento);
        Assert.Equal(primeira, regra.VigenteDe);
        var celula = CelulaDe(tela, medico, "Consulta");
        Assert.DoesNotContain("falta", celula.ClassList);
        // O espaço entre o nome e o valor não quebra (D200).
        Assert.Contains("Amil\u00A070,00", celula.ParentElement!.TextContent);
        Assert.Contains("+1 convênio", celula.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Grade_a_consulta_de_especialidade_lista_as_especialidades_e_grava_valores_diferentes_num_salvar()
    {
        // Homologação do PR 112 (dez/2026), o dono: "só dá para colocar 1 especialidade. Como faremos com as outras? E
        // se as outras forem valores diferentes?". Uma linha por especialidade, cada uma com o seu valor, um Salvar só.
        var medico = await SessoesSemRegraAsync("Dra. Grade Especialidades", "Amil", Convenio.Amil, TipoCodigo.Consulta, Hoje);
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.ValoresDoRepasse)));
        Assentar(tela);

        CelulaDe(tela, medico, "Consulta").Click();
        Assentar(tela);
        tela.FindAll(".modal button").Single(b => b.TextContent.Trim() == "Consulta de especialidade").Click();
        Assert.Contains("segue o valor padrão da consulta", tela.Find(".modal").TextContent);
        tela.Find(".modal input[aria-label='Valor da consulta de Psiquiatria']").Input("70,00");
        tela.Find(".modal input[aria-label='Valor da consulta de Geriatria']").Input("62,00");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        using var db = Db();
        var regras = db.RegrasRepasse.Where(r => r.ProfissionalId == medico.Id).ToList();
        Assert.Equal(2, regras.Count);
        Assert.All(regras, r => Assert.Equal(TipoCodigo.ConsultaEspecialidade, r.TipoGuia));
        Assert.Equal(70m, regras.Single(r => r.EspecialidadeCodigo == nameof(Especialidade.Psiquiatria)).ValorPorAtendimento);
        Assert.Equal(62m, regras.Single(r => r.EspecialidadeCodigo == nameof(Especialidade.Geriatria)).ValorPorAtendimento);
        Assert.Contains("Psiquiatria 70,00", CelulaDe(tela, medico, "Consulta").ParentElement!.TextContent);
    }

    [Fact]
    public void Precos_e_prazos_o_preco_novo_entra_pela_celula_e_o_prazo_pelo_cabecalho()
    {
        using var ctx = Contexto();
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.PrecosEPrazos)));
        Assentar(tela);

        AngleSharp.Dom.IElement Celula() => tela.FindAll("button.repasse-valor")
            .Single(b => b.GetAttribute("aria-label")!.StartsWith("Preventivo, Petrobras:", StringComparison.Ordinal));
        Celula().Click();
        Assentar(tela);
        tela.Find(".modal input[aria-label='Novo valor']").Input("88,40");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);
        Assert.Contains("88,40", Celula().TextContent);

        tela.FindAll("th button").Single(b => b.GetAttribute("aria-label")!.StartsWith("Prazo de Petrobras:", StringComparison.Ordinal)).Click();
        Assentar(tela);
        tela.Find(".modal input[aria-label='Prazo em dias']").Change("61");
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);
        Assert.Contains("paga em 61 dias", tela.Find("table.precos-grade thead").TextContent);

        using var db = Db();
        var gravado = db.Set<PrecoConvenio>().Single(p => p.ConvenioCodigo == "Petrobras" && p.Tipo == TipoCodigo.Preventivo && p.Valor == 88.40m);
        Assert.Null(gravado.VigenteAte);
        Assert.NotNull(gravado.VigenteDe);
    }

    [Fact]
    public async Task D110_a_rentabilidade_troca_o_periodo_atualiza_e_volta_com_dois_codigos_de_mesmo_nome()
    {
        // Duas entradas do cadastro com o MESMO nome. Com o nome como chave da linha, a primeira pintura
        // passava, e a segunda (1 mês, 3 meses, 12 meses, Atualizar ou o Voltar do navegador vindo da
        // Tabela de preço) parava a sessão inteira, sem mensagem.
        var a = $"CS{Guid.NewGuid().ToString("N")[..6]}";
        var b = $"CS{Guid.NewGuid().ToString("N")[..6]}";
        await AtendimentoDeHojeAsync(a, Convenio.UnimedPadrao);
        await AtendimentoDeHojeAsync(b, Convenio.UnimedPadrao);
        CatalogoConvenios.Atualizar([
            new EntradaConvenio(a, NomeRepetido, Convenio.UnimedPadrao, true),
            new EntradaConvenio(b, NomeRepetido, Convenio.UnimedPadrao, true)]);
        try
        {
            using var ctx = Contexto();
            var sinal = new SinalDeVolta();
            var tela = ctx.RenderComponent<Raiz>(p => p
                .Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.RentabilidadePorConvenio))
                .Add(x => x.Sinal, sinal));
            Assentar(tela);
            Assert.Equal(2, LinhasDeNomeRepetido(tela));

            foreach (var meses in new[] { 1, 3, 12, 6 })
            {
                var rotulo = meses == 1 ? "1 mês" : $"{meses} meses";
                Janela(tela, rotulo).Click();
                var periodo = RentabilidadeNaTela.RotuloDoPeriodo(RentabilidadeNaTela.Intervalo(Hoje, meses));
                Esperar(() => tela.Find(".rent-kpis .kpi-nota").TextContent.Trim() == periodo);
                Assentar(tela);
                Assert.Equal("true", Janela(tela, rotulo).GetAttribute("aria-pressed"));
                Assert.Equal(2, LinhasDeNomeRepetido(tela));
            }

            tela.FindAll(".cabecalho .acoes button").Single(x => x.TextContent.Trim() == "Atualizar").Click();
            Assentar(tela);
            Assert.Equal(2, LinhasDeNomeRepetido(tela));

            // O Voltar do navegador: a tela continua montada e relê ao voltar à vista (F5.4).
            sinal.Avisar();
            Assentar(tela);
            Assert.Equal(2, LinhasDeNomeRepetido(tela));

            // E a tela continua respondendo depois disso.
            Janela(tela, "1 mês").Click();
            var mes = RentabilidadeNaTela.RotuloDoPeriodo(RentabilidadeNaTela.Intervalo(Hoje, 1));
            Esperar(() => tela.Find(".rent-kpis .kpi-nota").TextContent.Trim() == mes);
        }
        finally
        {
            CatalogoConvenios.Atualizar([]);
        }
    }

    [Fact]
    public async Task D98_o_repasse_do_mes_diz_as_sessoes_sem_preco_nao_deixa_fechar_e_poe_o_preco_na_gaveta()
    {
        // Regra de percentual: uma sessão de convênio com preço e duas de um código sem preço, que o fechamento lançaria
        // com R$ 0,00 sem dizer nada. A linha não oferece Fechar, e o "Pôr preço" resolve sem sair da tela (21/12/2026).
        var primeiro = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var comPreco = $"CP{Guid.NewGuid().ToString("N")[..6]}";
        var semPreco = $"SP{Guid.NewGuid().ToString("N")[..6]}";
        var medico = await SessoesSemRegraAsync("Dra. D98", semPreco, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, primeiro, primeiro.AddDays(1));
        await SessoesDoMedicoAsync(medico, comPreco, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, primeiro.AddDays(2));
        using (var db = Db())
        {
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = comPreco, Tipo = TipoCodigo.Acupuntura, Valor = 100m });
            await db.SaveChangesAsync();
            await new RepasseService(new ClinicaRepositorio(db)).SalvarRegraAsync(new RegraRepasse
            {
                ProfissionalId = medico.Id, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true, VigenteDe = primeiro
            }, "teste");
        }

        var host = new HostMudo();
        using var ctx = Contexto(host);
        var tela = AbrirORepasse(ctx);

        var linha = LinhaDoRepasse(tela, medico);
        Assert.Contains("2 sessões de convênio sem preço na tabela, e o percentual depende dele", linha.TextContent);
        Assert.Contains("Com pendência", linha.TextContent);
        Assert.DoesNotContain(linha.QuerySelectorAll("button"), b => b.TextContent.Trim() == "Fechar");

        linha.QuerySelectorAll("button.link").Single(b => b.TextContent.Trim().StartsWith("Pôr preço", StringComparison.Ordinal)).Click();
        Esperar(() => tela.FindAll(".modal input[aria-label='Novo valor']").Count == 1);
        Assert.Equal(primeiro.ToString("yyyy-MM-dd"), tela.Find(".modal input[aria-label='Vale desde']").GetAttribute("value"));
        tela.Find(".modal input[aria-label='Novo valor']").Input("80,00");
        // A conta acompanha o que se digita: 50% de 80,00.
        Assert.Contains("40,00 (50%)", tela.Find(".modal .conta-clinica").TextContent);
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        Assert.Empty(host.Navegacoes);
        using (var leitura = Db())
        {
            var preco = leitura.PrecosConvenio.Single(p => p.ConvenioCodigo == semPreco);
            Assert.Equal((TipoCodigo.Acupuntura, 80m, (DateOnly?)primeiro), (preco.Tipo, preco.Valor, preco.VigenteDe));
            Assert.False(leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id), "nada foi fechado com R$ 0,00 calado");
        }
        linha = LinhaDoRepasse(tela, medico);
        Assert.DoesNotContain("sem preço", linha.TextContent);
        Assert.Contains(Formato.Dinheiro(130m), linha.TextContent);
        Assert.Contains(linha.QuerySelectorAll("button"), b => b.TextContent.Trim() == "Fechar");
    }

    [Fact]
    public async Task D98_no_valor_fixo_a_previa_avisa_o_sem_preco_e_fechar_grava_com_o_vencimento_escolhido()
    {
        // Regra de valor fixo: as duas sessões de um código sem preço pagam o fixo do mesmo jeito. A prévia avisa, Cancelar
        // não grava, e Fechar grava com o vencimento escolhido, nunca uma data que já passou.
        var primeiro = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var semPreco = $"SP{Guid.NewGuid().ToString("N")[..6]}";
        var medico = await SessoesSemRegraAsync("Dr. D98 Fixo", semPreco, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, primeiro, primeiro.AddDays(1));
        using (var db = Db())
            await new RepasseService(new ClinicaRepositorio(db)).SalvarRegraAsync(new RegraRepasse
            {
                ProfissionalId = medico.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 40m, Ativa = true, VigenteDe = primeiro
            }, "teste");

        var host = new HostMudo();
        using var ctx = Contexto(host);
        var tela = AbrirORepasse(ctx);
        Assert.Contains("2 sessões de convênio sem preço na tabela", LinhaDoRepasse(tela, medico).TextContent);

        AbrirOFechar(tela, medico);
        var previa = tela.Find(".modal").TextContent;
        Assert.Contains(medico.Nome, previa);
        Assert.Contains(Formato.Dinheiro(80m), previa);
        Assert.Contains("2 sessões de convênio sem preço na tabela: o valor fixo não depende do preço.", previa);
        tela.FindAll(".modal-rodape button").Single(x => x.TextContent.Trim() == "Cancelar").Click();
        Esperar(() => tela.FindAll(".modal").Count == 0);
        using (var leitura = Db())
            Assert.False(leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id), "Cancelar não fecha");

        AbrirOFechar(tela, medico);
        tela.Find(".modal input[aria-label='Vencimento da conta a pagar']").Change(Hoje.AddDays(-1).ToString("yyyy-MM-dd"));
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => tela.Find(".modal").TextContent.Contains("O vencimento já passou"));
        using (var leitura = Db())
            Assert.False(leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id), "a conta nunca nasce vencida");

        var vencimento = Hoje.AddDays(5);
        tela.Find(".modal input[aria-label='Vencimento da conta a pagar']").Change(vencimento.ToString("yyyy-MM-dd"));
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id); });
        Esperar(() => tela.FindAll(".modal").Count == 0);
        Assentar(tela);

        using var depois = Db();
        var apurado = depois.RepassesApurados.Single(r => r.ProfissionalId == medico.Id);
        Assert.Equal(80m, apurado.Valor);
        Assert.Equal(2, apurado.Atendimentos);
        Assert.Equal(vencimento, depois.Lancamentos.Single(l => l.Id == apurado.LancamentoFinanceiroId).DataVencimento);
        Assert.Contains($"vence {vencimento:dd/MM/yyyy}", LinhaDoRepasse(tela, medico).TextContent);
        Assert.Empty(host.Navegacoes);
    }

    [Fact]
    public async Task Homologacao_21_12_o_demonstrativo_abre_e_o_estornar_grava_no_primeiro_clique()
    {
        // Homologação 21/12/2026: (1) o Demonstrativo baixava o PDF direto; agora abre (aba no navegador, prévia no app).
        // (4) o primeiro clique no botão do diálogo, depois de escrever o motivo, "não fazia nada". (8) o botão da linha
        // fechada era um "Cancelar" sem borda; é "Estornar", com borda (nova Gestão, 21/12/2026: pede o motivo).
        var primeiro = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var codigo = $"HD{Guid.NewGuid().ToString("N")[..6]}";
        var medico = await SessoesSemRegraAsync("Dr. Desfazer 2112", codigo, Convenio.UnimedPadrao, TipoCodigo.Acupuntura, primeiro);
        using (var db = Db())
        {
            db.PrecosConvenio.Add(new PrecoConvenio { ConvenioCodigo = codigo, Tipo = TipoCodigo.Acupuntura, Valor = 100m });
            await db.SaveChangesAsync();
            await new RepasseService(new ClinicaRepositorio(db)).SalvarRegraAsync(new RegraRepasse
            {
                ProfissionalId = medico.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = 40m, Ativa = true, VigenteDe = primeiro
            }, "teste");
        }

        var host = new HostMudo();
        using var ctx = Contexto(host);
        var tela = AbrirORepasse(ctx);

        LinhaDoRepasse(tela, medico).QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Demonstrativo").Click();
        Esperar(() => host.Previas.Count == 1);
        Assert.Empty(host.Baixados);

        AbrirOFechar(tela, medico);
        tela.FindAll(".modal input[type='checkbox']").Last().Change(false);
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id && r.CanceladoEm == null); });
        Assentar(tela);

        var desfazer = LinhaDoRepasse(tela, medico).QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Estornar");
        Assert.Contains("botao", desfazer.ClassList);
        Assert.DoesNotContain("fantasma", desfazer.ClassList);
        desfazer.Click();
        Esperar(() => tela.FindAll(".modal textarea").Count == 1);
        tela.Find(".modal textarea").Input("refazer com o valor novo");
        var confirmar = tela.FindAll(".modal-rodape button").Single(b => b.TextContent.Trim() == "Estornar");
        Assert.Contains("perigo", confirmar.ClassList);
        confirmar.Click();

        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id && r.CanceladoEm != null); });
        Assentar(tela);
        Assert.Empty(tela.FindAll(".modal"));
        Assert.Contains(LinhaDoRepasse(tela, medico).QuerySelectorAll("button"), b => b.TextContent.Trim() == "Fechar");
    }

    [Fact]
    public async Task D94_a_particular_nao_paga_aparece_com_o_motivo_e_o_apurar_diz_que_ela_fica_de_fora()
    {
        // Duas sessões particulares, uma paga e uma não: a linha e a lista mostram a não paga com R$ 0,00 e o
        // motivo, sem "sem valor definido"; o Fechar paga só a que entrou dinheiro e diz que a outra fica de fora.
        var primeiro = new DateOnly(Hoje.Year, Hoje.Month, 1);
        var medico = new Profissional { Nome = $"Dra. D94 {Guid.NewGuid().ToString("N")[..6]}" };
        using (var db = Db())
        {
            db.Add(medico);
            await db.SaveChangesAsync();
            await new RepasseService(new ClinicaRepositorio(db)).SalvarRegraAsync(new RegraRepasse
            {
                ProfissionalId = medico.Id, Base = BaseRepasse.PercentualDaReceita, Percentual = 50m, Ativa = true, VigenteDe = primeiro
            }, "teste");
        }
        await SessaoParticularAsync(medico, primeiro, pago: 200m);
        var naoPaga = await SessaoParticularAsync(medico, primeiro.AddDays(1), pago: null);

        var host = new HostMudo();
        using var ctx = Contexto(host);
        var tela = AbrirORepasse(ctx);
        var linha = LinhaDoRepasse(tela, medico);
        Assert.Contains("1 sessão particular aguardando pagamento", linha.TextContent);

        linha.QuerySelector("button[aria-label='Ver as sessões']")!.Click();
        Assentar(tela);
        var celulas = tela.FindAll("tr.repasse-detalhe tbody tr")
            .Single(t => t.TextContent.Contains(naoPaga, StringComparison.Ordinal)).QuerySelectorAll("td");
        Assert.Contains("Aguardando pagamento", celulas[1].TextContent);
        Assert.Equal(Formato.Dinheiro(0m), celulas[4].TextContent.Trim());
        Assert.DoesNotContain("tom-perigo", celulas[5].ClassName ?? "");
        Assert.NotEqual("sem valor definido", celulas[5].TextContent.Trim());

        AbrirOFechar(tela, medico);
        var aviso = tela.Find(".modal").TextContent;
        Assert.Contains(medico.Nome, aviso);
        var celulasDaPrevia = tela.FindAll(".modal .fechar-previa tbody td").Select(c => c.TextContent.Trim()).ToList();
        Assert.Equal("1", celulasDaPrevia[1]);
        Assert.Equal(Formato.Dinheiro(100m), celulasDaPrevia[^1]);
        Assert.Contains("1 sessão particular aguardando pagamento fica de fora.", aviso);
        tela.Find(".modal-rodape button.botao.primario").Click();
        Esperar(() => { using var leitura = Db(); return leitura.RepassesApurados.Any(r => r.ProfissionalId == medico.Id); });

        using var depois = Db();
        var apurado = depois.RepassesApurados.Single(r => r.ProfissionalId == medico.Id);
        Assert.Equal(100m, apurado.Valor);
        Assert.Equal(1, apurado.Atendimentos);
    }

    /// <summary>Uma sessão particular REALIZADA de um paciente novo, atendida pelo médico; com o recebimento, se pedido. Devolve o nome do paciente.</summary>
    private async Task<string> SessaoParticularAsync(Profissional medico, DateOnly dia, decimal? pago)
    {
        using var db = Db();
        var paciente = new Paciente
        {
            Nome = $"Particular D94 {Guid.NewGuid():N}", Convenio = Convenio.Personalizado, ConvenioCodigo = ConvenioCadastro.CodigoParticular
        };
        db.Add(paciente);
        await db.SaveChangesAsync();
        var atendimento = new Atendimento
        {
            PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 30))
        };
        db.Atendimentos.Add(atendimento);
        await db.SaveChangesAsync();
        db.Codigos.Add(new CodigoFaturamento
        {
            AtendimentoId = atendimento.Id, Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro,
            DataPrevistaFaturamento = dia, Status = StatusCodigo.NaoAplicavel
        });
        db.Agendamentos.Add(new Agendamento
        {
            PacienteId = paciente.Id, ProfissionalId = medico.Id, AtendimentoId = atendimento.Id,
            DataHora = dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado,
            ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
        });
        if (pago is { } valor)
            db.Lancamentos.Add(new LancamentoFinanceiro
            {
                Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado, Valor = valor, Data = dia, DataPagamento = dia,
                Descricao = "Sessão particular", AtendimentoId = atendimento.Id, FormaPagamento = FormaPagamento.Pix
            });
        await db.SaveChangesAsync();
        return paciente.Nome;
    }

    /// <summary>Abre a tela Repasse no mês atual: nos dez primeiros dias ela abre no mês que acabou.</summary>
    private static IRenderedComponent<Raiz> AbrirORepasse(TestContext ctx)
    {
        var tela = ctx.RenderComponent<Raiz>(p => p.Add(x => x.Tela, typeof(Clinica.Ui.Blazor.Telas.RepasseDoMes)));
        Assentar(tela);
        if (Clinica.Application.Modelos.FechamentoDoRepasse.MesDeAbertura(Hoje).Month != Hoje.Month)
        {
            tela.Find("button[aria-label='Próximo mês']").Click();
            Assentar(tela);
        }
        return tela;
    }

    private static void AbrirOFechar(IRenderedComponent<Raiz> tela, Profissional medico)
    {
        LinhaDoRepasse(tela, medico).QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Fechar").Click();
        Esperar(() => tela.FindAll(".modal").Count == 1);
    }

    private static AngleSharp.Dom.IElement LinhaDoRepasse(IRenderedComponent<Raiz> tela, Profissional medico)
        => tela.FindAll("section[aria-label='Repasse por profissional'] tbody tr")
            .Single(l => l.QuerySelector("span.principal")?.TextContent.Contains(medico.Nome, StringComparison.Ordinal) == true);

    private const string NomeRepetido = "Unimed Costa do Sol D110";

    private static AngleSharp.Dom.IElement Janela(IRenderedComponent<Raiz> tela, string rotulo)
        => tela.FindAll("[aria-label='Meses'] button").Single(x => x.TextContent.Trim() == rotulo);

    private static int LinhasDeNomeRepetido(IRenderedComponent<Raiz> tela)
        => tela.FindAll("section[aria-label='Por convênio'] tbody tr span.principal")
            .Count(s => s.TextContent.Trim() == NomeRepetido);

    private static readonly DateOnly Hoje = DateOnly.FromDateTime(HoraDaClinica.Agora());

    /// <summary>O botão da célula da grade de valores (médico × tipo), pelo nome que o leitor de tela lê.</summary>
    private static AngleSharp.Dom.IElement CelulaDe(IRenderedComponent<Raiz> tela, Profissional medico, string tipo)
        => tela.FindAll("section[aria-label='Valores por profissional'] button.repasse-valor")
            .Single(b => b.GetAttribute("aria-label")?.StartsWith($"{medico.Nome} · {tipo}:", StringComparison.Ordinal) == true);

    /// <summary>
    /// Um médico novo e as sessões REALIZADAS dele, de convênio e sem regra nenhuma, nos dias pedidos (o
    /// horário diz quem atendeu, como no Repasse do mês).
    /// </summary>
    private async Task<Profissional> SessoesSemRegraAsync(string nome, string codigo, Convenio familia, TipoCodigo tipo, params DateOnly[] dias)
    {
        var medico = new Profissional { Nome = $"{nome} {Guid.NewGuid().ToString("N")[..6]}" };
        using (var db = Db())
        {
            db.Add(medico);
            await db.SaveChangesAsync();
        }
        await SessoesDoMedicoAsync(medico, codigo, familia, tipo, dias);
        return medico;
    }

    /// <summary>Sessões REALIZADAS de um paciente novo do convênio pedido, atendidas pelo médico, nos dias pedidos.</summary>
    private async Task SessoesDoMedicoAsync(Profissional medico, string codigo, Convenio familia, TipoCodigo tipo, params DateOnly[] dias)
    {
        using var db = Db();
        var paciente = new Paciente { Nome = $"Paciente {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
        db.Add(paciente);
        await db.SaveChangesAsync();
        foreach (var dia in dias.Distinct())
        {
            var atendimento = new Atendimento
            {
                PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 30))
            };
            db.Atendimentos.Add(atendimento);
            await db.SaveChangesAsync();
            db.Codigos.Add(new CodigoFaturamento
            {
                AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro,
                DataPrevistaFaturamento = dia, Status = StatusCodigo.Baixado, DataBaixa = dia
            });
            db.Agendamentos.Add(new Agendamento
            {
                PacienteId = paciente.Id, ProfissionalId = medico.Id, AtendimentoId = atendimento.Id,
                DataHora = dia.ToDateTime(new TimeOnly(9, 0)), Status = StatusAgendamento.Realizado,
                ModalidadePrevista = ModalidadeAtendimento.AcupunturaSimples
            });
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Um atendimento de convênio HOJE, para o mês corrente ter a linha que o teste clica.</summary>
    private async Task AtendimentoDeHojeAsync(string codigo, Convenio familia)
    {
        using var db = Db();
        var repo = new ClinicaRepositorio(db);
        var paciente = new Paciente { Nome = $"Paciente {codigo} {Guid.NewGuid():N}", Convenio = familia, ConvenioCodigo = codigo };
        await repo.AdicionarPacienteAsync(paciente);
        await repo.SalvarAsync();
        await new AtendimentoService(repo).LancarAsync(paciente.Id, Hoje, ModalidadeAtendimento.AcupunturaSimples);
    }

    private static List<AngleSharp.Dom.IElement> LinhasDosConvenios(IRenderedComponent<Raiz> tela)
        => tela.FindAll("section[aria-label='Convênios do mês'] tbody tr").Where(l => l.QuerySelector("span.principal") is not null).ToList();

    private ClinicaDbContext Db() => new(new DbContextOptionsBuilder<ClinicaDbContext>().UseSqlite(_banco.Conexao).Options);

    private TestContext Contexto(HostMudo? host = null)
    {
        var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddClinica("Host=teste;Database=teste");
        foreach (var d in ctx.Services.Where(d =>
                     d.ServiceType == typeof(DbContextOptions<ClinicaDbContext>) ||
                     d.ServiceType == typeof(DbContextOptions) ||
                     d.ServiceType == typeof(ClinicaDbContext)).ToList())
            ctx.Services.Remove(d);
        ctx.Services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite(_banco.Conexao));
        ctx.Services.AddTelasBlazor();
        ctx.Services.AddSingleton<IHostDaTela>(host ?? new HostMudo());
        return ctx;
    }

    private static void Assentar(IRenderedComponent<Raiz> tela)
    {
        var prazo = DateTime.UtcNow + Prazo;
        var anterior = string.Empty;
        var estavel = 0;
        while (DateTime.UtcNow < prazo)
        {
            Thread.Sleep(50);
            var agora = tela.Markup;
            estavel = agora == anterior ? estavel + 1 : 0;
            anterior = agora;
            if (estavel >= 3 && !agora.Contains("class=\"esqueleto\"")) return;
        }
        throw new TimeoutException("A tela não terminou de carregar.");
    }

    private static void Esperar(Func<bool> condicao)
    {
        var prazo = DateTime.UtcNow + Prazo;
        while (DateTime.UtcNow < prazo)
        {
            // A tela e o teste dividem a MESMA conexão em memória: ler no meio da gravação da tela
            // devolve "database is locked" (5/6). Isso é "ainda não", não falha.
            try { if (condicao()) return; }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 5 or 6) { }
            Thread.Sleep(50);
        }
        throw new TimeoutException("A condição não aconteceu a tempo.");
    }

    private sealed class HostMudo : IHostDaTela
    {
        public Task<string?> ExportarCsvAsync(IReadOnlyList<string> c, IReadOnlyList<IReadOnlyList<string>> l, string n) => Task.FromResult<string?>(null);
        /// <summary>Os arquivos que a tela mandou baixar (na web, <c>SalvarEAbrirAsync</c> é download).</summary>
        public List<string> Baixados { get; } = [];
        public Task<string?> SalvarEAbrirAsync(byte[] c, string n, string f, string e) { Baixados.Add(n); return Task.FromResult<string?>(null); }
        /// <summary>Os PDFs que a tela mandou ABRIR para ver e imprimir (na web, numa aba).</summary>
        public List<string> Previas { get; } = [];
        public Task<string?> AbrirPreviaAsync(byte[] pdf, string nomeSugerido) { Previas.Add(nomeSugerido); return Task.FromResult<string?>(null); }
        public Task<ArquivoEscolhido?> EscolherArquivoAsync(string f, string t) => Task.FromResult<ArquivoEscolhido?>(null);
        public Task<bool> CopiarAsync(string texto) => Task.FromResult(true);
        /// <summary>As telas que a tela pediu para abrir, em ordem.</summary>
        public List<string> Navegacoes { get; } = [];
        public Task<bool> NavegarAsync(string chave) { Navegacoes.Add(chave); return Task.FromResult(false); }
        public Task<bool> AbrirEnderecoAsync(string url) => Task.FromResult(false);
        public Task<bool> AbrirFichaDoPacienteAsync(int pacienteId) => Task.FromResult(false);
        public Task<string?> PerguntarOndeSalvarAsync(string n, string f, string e) => Task.FromResult<string?>(null);
        public Task<string?> PerguntarPastaAsync(string t) => Task.FromResult<string?>(null);
        public Task<string?> GravarArquivoAsync(string c, byte[] b) => Task.FromResult<string?>(null);
    }
}

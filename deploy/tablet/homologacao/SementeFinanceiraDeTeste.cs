using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PrepararHomologacao;

/// <summary>
/// Dados financeiros FICTÍCIOS para testar a UX na homologação (pedido do Lucas em 21/12/2026: "enriquece o sistema
/// com dados financeiros para que a gente possa testar e verificar a UX"). Só roda no banco de homologação (o regex
/// do Program.cs) e uma vez só: a marca em Configuracoes impede a segunda. Nada aqui é de pessoa real.
///
/// Como se acha depois: profissionais e pacientes com "(teste)" no nome, e tudo com CriadoPor = <see cref="Marca"/>.
///
/// O que entra:
/// - três profissionais com os valores do Repasse (valor por tipo, por especialidade e um percentual);
/// - catorze pacientes, parte particular e parte Unimed e Amil;
/// - sessões realizadas de 1º/11 até hoje, com o horário do profissional, o pagamento particular (Pix, dinheiro,
///   débito, crédito à vista e parcelado, algumas "fica a receber") e, no convênio, os códigos e a receita (novembro
///   recebido em 10/12, dezembro a receber em 10/01);
/// - seis meses de caixa (folha, aluguel, impostos, insumos, energia, internet, contador, repasses dos convênios);
/// - contas a pagar e a receber em aberto (vencidas, desta semana e futuras), um parcelamento e contas fixas;
/// - o estoque: itens, entradas com lote e validade, consumo nas sessões, uma perda e um acerto.
/// </summary>
public static class SementeFinanceiraDeTeste
{
    public const string Marca = "teste-ux-hml";
    public const string Chave = "HomologacaoDadosFinanceirosTeste";

    public static string? Semear(ClinicaDbContext db, DateOnly hoje)
    {
        if (db.Set<ConfiguracaoGlobal>().Any(c => c.Chave == Chave)) return null;
        var rnd = new Random(2112);
        var inicioMes = new DateOnly(hoje.Year, hoje.Month, 1);
        var contagem = new Dictionary<string, int>();
        void Conta(string o, int n = 1) => contagem[o] = contagem.GetValueOrDefault(o) + n;

        // ===== Plano de contas: usa o que existir pelo nome, cria o que faltar =====
        var categorias = db.Set<CategoriaFinanceira>().ToList();
        int Cat(string nome, TipoLancamento tipo)
        {
            var c = categorias.FirstOrDefault(x => x.Nome == nome && x.Tipo == tipo);
            if (c is null)
            {
                c = new CategoriaFinanceira { Codigo = "HML_" + new string(nome.Where(char.IsLetter).ToArray()).ToUpperInvariant(), Nome = nome, Tipo = tipo, Ordem = 90 };
                db.Add(c);
                db.SaveChanges();
                categorias.Add(c);
            }
            return c.Id;
        }
        var cConvenios = Cat("Convênios", TipoLancamento.Entrada);
        var cParticular = Cat("Particular", TipoLancamento.Entrada);
        var cPacotes = Cat("Pacotes", TipoLancamento.Entrada);
        var cOutrasEntradas = Cat("Outras receitas", TipoLancamento.Entrada);
        var cFolha = Cat("Folha de pagamento", TipoLancamento.Saida);
        var cAluguel = Cat("Aluguel", TipoLancamento.Saida);
        var cInsumos = Cat("Insumos e medicamentos", TipoLancamento.Saida);
        var cImpostos = Cat("Impostos", TipoLancamento.Saida);
        var cMarketing = Cat("Marketing", TipoLancamento.Saida);
        var cServicos = Cat("Serviços e manutenção", TipoLancamento.Saida);
        var cUtilidades = Cat("Energia, água e internet", TipoLancamento.Saida);
        var cRepasse = Cat("Repasse aos profissionais", TipoLancamento.Saida);

        // ===== Profissionais e os valores do Repasse =====
        Profissional Prof(string nome, string curto, string registro, string conselho, string numero, string cbo) =>
            db.Add(new Profissional
            {
                Nome = nome, NomeCurto = curto, RegistroConselho = registro, ConselhoProfissional = conselho,
                NumeroConselho = numero, UfConselho = "33", Cbos = cbo, Ativo = true
            }).Entity;
        var helena = Prof("Dra. Helena Duarte (teste)", "Dra. Helena (teste)", "CRM-RJ 000001 (fictício)", "06", "000001", "225105");
        var marcos = Prof("Dr. Marcos Vieira (teste)", "Dr. Marcos (teste)", "CRM-RJ 000002 (fictício)", "06", "000002", "225133");
        var bianca = Prof("Bianca Moraes (teste)", "Bianca (teste)", "CREFITO-2 000003-F (fictício)", "05", "000003F", "223605");
        db.SaveChanges();
        Conta("profissionais", 3);

        var vigencia = inicioMes.AddMonths(-6);
        void Valor(Profissional p, TipoCodigo tipo, decimal valor, string? especialidade = null, string? convenio = null) =>
            db.Add(new RegraRepasse
            {
                ProfissionalId = p.Id, Base = BaseRepasse.ValorPorAtendimento, ValorPorAtendimento = valor, TipoGuia = tipo,
                EspecialidadeCodigo = especialidade, ConvenioCodigo = convenio, VigenteDe = vigencia, CriadoPor = Marca
            });
        // A grade do Repasse que o Lucas descreveu: "150,00 80,00 40,00 30,00" para BSV, acupuntura, consulta e eletro.
        Valor(helena, TipoCodigo.Bsv, 150m);
        Valor(helena, TipoCodigo.Acupuntura, 80m);
        Valor(helena, TipoCodigo.Consulta, 40m);
        Valor(helena, TipoCodigo.Eletroacupuntura, 30m);
        Valor(helena, TipoCodigo.Consulta, 45m, convenio: "Amil");
        Valor(marcos, TipoCodigo.Consulta, 60m);
        Valor(marcos, TipoCodigo.ConsultaEspecialidade, 90m, Especialidade.Psiquiatria.ToString());
        Valor(marcos, TipoCodigo.ConsultaEspecialidade, 75m, Especialidade.Geriatria.ToString());
        Valor(marcos, TipoCodigo.Acupuntura, 70m);
        db.Add(new RegraRepasse
        {
            ProfissionalId = bianca.Id, Base = BaseRepasse.PercentualDaReceita, Percentual = 35m,
            VigenteDe = vigencia, CriadoPor = Marca, Observacoes = "Fictício: 35% do que o paciente pagou."
        });
        db.SaveChanges();
        Conta("valores de repasse", 10);

        // ===== Tabela de preços do convênio: só acrescenta o que não houver ativo =====
        var precos = db.Set<PrecoConvenio>().Where(p => p.Ativo).ToList();
        var tabela = new Dictionary<(string, TipoCodigo), decimal>
        {
            [("UnimedPadrao", TipoCodigo.Consulta)] = 120m, [("UnimedPadrao", TipoCodigo.Acupuntura)] = 85m,
            [("UnimedPadrao", TipoCodigo.Eletroacupuntura)] = 40m, [("UnimedPadrao", TipoCodigo.Bsv)] = 310m,
            [("Amil", TipoCodigo.Consulta)] = 140m, [("Amil", TipoCodigo.Acupuntura)] = 95m,
            [("Amil", TipoCodigo.Eletroacupuntura)] = 45m,
        };
        foreach (var ((convenio, tipo), valor) in tabela.ToList())
        {
            var existente = precos.FirstOrDefault(p => p.ConvenioCodigo == convenio && p.Tipo == tipo && p.Especialidade is null);
            if (existente is not null) { tabela[(convenio, tipo)] = existente.Valor; continue; }
            db.Add(new PrecoConvenio { ConvenioCodigo = convenio, Tipo = tipo, Valor = valor, VigenteDe = vigencia, Ativo = true, CriadoPor = Marca });
            Conta("preços de convênio");
        }
        db.SaveChanges();

        // ===== Pacientes =====
        Paciente Pac(string nome, Convenio convenio, string? codigo, int i) =>
            db.Add(new Paciente
            {
                Nome = nome + " (teste)", Convenio = convenio, ConvenioCodigo = codigo,
                Telefone = $"(21) 90000-00{i:D2}", DataNascimento = new DateOnly(1962 + i * 2, 1 + i % 12, 3 + i),
                Observacoes = "DADOS FICTÍCIOS de homologação."
            }).Entity;
        var particulares = new[]
        {
            Pac("Ana Beatriz Souza", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 1), Pac("Carlos Eduardo Lima", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 2),
            Pac("Fernanda Ribeiro", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 3), Pac("João Pedro Alves", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 4),
            Pac("Mariana Costa", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 5), Pac("Paulo Henrique Martins", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 6),
            Pac("Renata Oliveira", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 7), Pac("Tiago Fernandes", Convenio.Personalizado, ConvenioCadastro.CodigoParticular, 8),
        };
        var unimed = new[]
        {
            Pac("Luciana Prado", Convenio.UnimedPadrao, "UnimedPadrao", 9), Pac("Roberto Nunes", Convenio.UnimedPadrao, "UnimedPadrao", 10),
            Pac("Sandra Mello", Convenio.UnimedPadrao, "UnimedPadrao", 11), Pac("Vítor Albuquerque", Convenio.UnimedPadrao, "UnimedPadrao", 12),
        };
        var amil = new[] { Pac("Helena Cardoso", Convenio.Amil, "Amil", 13), Pac("Otávio Rezende", Convenio.Amil, "Amil", 14) };
        db.SaveChanges();
        Conta("pacientes", particulares.Length + unimed.Length + amil.Length);

        // ===== Sessões de 1º do mês passado até hoje =====
        var mesPassado = inicioMes.AddMonths(-1);
        var precosParticular = new Dictionary<ModalidadeAtendimento, decimal>
        {
            [ModalidadeAtendimento.AcupunturaSimples] = 180m, [ModalidadeAtendimento.AcupunturaComEletro] = 220m,
            [ModalidadeAtendimento.BsvComAcupuntura] = 520m, [ModalidadeAtendimento.BsvApenas] = 450m, [ModalidadeAtendimento.Consulta] = 350m,
        };
        var numeroGuia = 81_000_000;
        var horaLivre = new Dictionary<(int, DateOnly), int>();
        var atendimentosDasSessoes = new List<(Atendimento A, Paciente P)>();

        Atendimento Sessao(Paciente p, Profissional prof, DateOnly dia, ModalidadeAtendimento m, bool particular, Especialidade? especialidade = null)
        {
            var hora = horaLivre.GetValueOrDefault((prof.Id, dia), 8);
            horaLivre[(prof.Id, dia)] = hora + 1;
            var quando = dia.ToDateTime(new TimeOnly(hora, 0));
            var a = db.Add(new Atendimento
            {
                PacienteId = p.Id, Data = dia, Modalidade = m, ModalidadeCodigo = m.ToString(), Particular = particular,
                EspecialidadeConsulta = m == ModalidadeAtendimento.Consulta ? especialidade ?? Especialidade.Acupuntura : null,
                EspecialidadeConsultaCodigo = m == ModalidadeAtendimento.Consulta ? (especialidade ?? Especialidade.Acupuntura).ToString() : null,
                Categoria = Clinica.Domain.Categoria.Verde, LancadoPor = Marca, LancadoEm = quando.AddMinutes(40), RealizadoEm = quando.AddMinutes(40)
            }).Entity;
            db.Add(new Agendamento
            {
                PacienteId = p.Id, ProfissionalId = prof.Id, DataHora = quando, ModalidadePrevista = m, ModalidadeCodigo = m.ToString(),
                Particular = particular, Status = StatusAgendamento.Realizado, Atendimento = a,
                DuracaoMinutos = m is ModalidadeAtendimento.BsvApenas or ModalidadeAtendimento.BsvComAcupuntura ? 60 : 40, CriadoPor = Marca
            });
            atendimentosDasSessoes.Add((a, p));
            return a;
        }

        void Particular(Paciente p, Profissional prof, DateOnly dia, ModalidadeAtendimento m)
        {
            var a = Sessao(p, prof, dia, m, particular: true);
            db.SaveChanges();
            var valor = precosParticular[m];
            var sorteio = rnd.NextDouble();
            var aReceber = sorteio < 0.1 && dia < hoje;
            var forma = sorteio switch { < 0.1 => (FormaPagamento?)null, < 0.45 => FormaPagamento.Pix, < 0.6 => FormaPagamento.Dinheiro, < 0.78 => FormaPagamento.CartaoDebito, _ => FormaPagamento.CartaoCredito };
            var l = new LancamentoFinanceiro
            {
                Data = dia, Tipo = TipoLancamento.Entrada, Valor = valor, Descricao = $"{NomeDa(m)} — {p.Nome}",
                Status = aReceber ? StatusLancamento.Previsto : StatusLancamento.Realizado,
                DataPagamento = aReceber ? null : dia, DataVencimento = aReceber ? dia.AddDays(7) : null,
                ValorOriginalObrigacao = aReceber ? valor : null,
                FormaPagamento = forma, CategoriaFinanceiraId = cParticular, PacienteId = p.Id, AtendimentoId = a.Id,
                CriadoPor = Marca, DocumentoReferencia = "Teste UX"
            };
            if (forma is FormaPagamento.CartaoDebito or FormaPagamento.CartaoCredito)
            {
                var credito = forma == FormaPagamento.CartaoCredito;
                l.Adquirente = "Stone"; l.Bandeira = rnd.Next(2) == 0 ? "Visa" : "Mastercard";
                l.ModalidadeCartao = credito ? ModalidadeCartao.CreditoAVista : ModalidadeCartao.Debito;
                l.Parcelas = 1;
                l.TaxaPercentual = credito ? 3.19m : 1.39m;
                l.ValorTaxa = Math.Round(valor * l.TaxaPercentual.Value / 100m, 2);
                l.PrevisaoRecebimento = dia.AddDays(credito ? 30 : 1);
                if (l.PrevisaoRecebimento < hoje.AddDays(-2)) l.RecebimentoConfirmadoEm = l.PrevisaoRecebimento;
                Conta("vendas no cartão");
            }
            db.Add(l);
            Conta(aReceber ? "sessões particulares a receber" : "sessões particulares pagas");
        }

        void ConvenioSessao(Paciente p, Profissional prof, DateOnly dia, ModalidadeAtendimento m, Especialidade? especialidade = null)
        {
            var a = Sessao(p, prof, dia, m, particular: false, especialidade);
            db.SaveChanges();
            var tipos = m switch
            {
                ModalidadeAtendimento.AcupunturaComEletro => new[] { TipoCodigo.Acupuntura, TipoCodigo.Eletroacupuntura },
                ModalidadeAtendimento.AcupunturaSimples => new[] { TipoCodigo.Acupuntura },
                ModalidadeAtendimento.BsvApenas => new[] { TipoCodigo.Bsv },
                _ => new[] { TipoCodigo.Consulta },
            };
            var doMesPassado = dia < inicioMes;
            var ordem = OrdemCodigo.Primeiro;
            foreach (var tipo in tipos)
            {
                var baixado = doMesPassado || rnd.NextDouble() < 0.6;
                var c = db.Add(new CodigoFaturamento
                {
                    AtendimentoId = a.Id, Tipo = tipo, Ordem = ordem,
                    FormaObtencao = ordem == OrdemCodigo.Primeiro ? FormaObtencao.NaoAplica : FormaObtencao.Sistema,
                    DataPrevistaFaturamento = dia, Status = baixado ? StatusCodigo.Baixado : StatusCodigo.Aberto,
                    DataBaixa = baixado ? (dia.AddDays(2) > hoje ? hoje : dia.AddDays(2)) : null,
                    NumeroGuiaReal = baixado ? $"{++numeroGuia}" : null, UsuarioBaixa = baixado ? Marca : null
                }).Entity;
                db.SaveChanges();
                ordem = OrdemCodigo.Segundo;
                if (!baixado) continue;
                var valor = tabela.GetValueOrDefault((p.ConvenioCodigo!, tipo), 0m);
                if (valor <= 0m) continue;
                // Novembro: o convênio pagou em 10/12. Dezembro: a receber em 10/01.
                var pagoEm = doMesPassado ? inicioMes.AddDays(9) : (DateOnly?)null;
                if (pagoEm > hoje) pagoEm = null;
                var vence = doMesPassado ? inicioMes.AddDays(9) : inicioMes.AddMonths(1).AddDays(9);
                db.Add(new LancamentoFinanceiro
                {
                    Data = dia, Tipo = TipoLancamento.Entrada, Valor = valor,
                    Descricao = $"{(p.Convenio == Convenio.Amil ? "Amil" : "Unimed")} — {NomeDo(tipo)} de {p.Nome}",
                    Status = pagoEm is null ? StatusLancamento.Previsto : StatusLancamento.Realizado,
                    DataPagamento = pagoEm, DataVencimento = vence, ValorOriginalObrigacao = valor,
                    FormaPagamento = FormaPagamento.Convenio, CategoriaFinanceiraId = cConvenios,
                    PacienteId = p.Id, AtendimentoId = a.Id, CodigoFaturamentoId = c.Id,
                    Convenio = p.Convenio, ConvenioCodigo = p.ConvenioCodigo, Contraparte = p.Convenio == Convenio.Amil ? "Amil" : "Unimed Costa do Sol",
                    DocumentoReferencia = doMesPassado ? "Demonstrativo 11/2026 (teste)" : null, CriadoPor = Marca
                });
                Conta(pagoEm is null ? "receitas de convênio a receber" : "receitas de convênio recebidas");
            }
        }

        var modalidadesHelena = new[] { ModalidadeAtendimento.AcupunturaComEletro, ModalidadeAtendimento.AcupunturaSimples, ModalidadeAtendimento.AcupunturaComEletro, ModalidadeAtendimento.BsvComAcupuntura };
        for (var dia = mesPassado; dia <= hoje; dia = dia.AddDays(1))
        {
            if (dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            var n = dia.Day;
            // Dra. Helena: 3 sessões por dia (2 particulares e 1 de convênio).
            Particular(particulares[n % particulares.Length], helena, dia, modalidadesHelena[n % modalidadesHelena.Length]);
            Particular(particulares[(n + 3) % particulares.Length], helena, dia, ModalidadeAtendimento.AcupunturaSimples);
            ConvenioSessao(unimed[n % unimed.Length], helena, dia, n % 5 == 0 ? ModalidadeAtendimento.BsvApenas : ModalidadeAtendimento.AcupunturaComEletro);
            // Dr. Marcos: consultas às terças e quintas (particular e convênio, com especialidade).
            if (dia.DayOfWeek is DayOfWeek.Tuesday or DayOfWeek.Thursday)
            {
                Particular(particulares[(n + 5) % particulares.Length], marcos, dia, ModalidadeAtendimento.Consulta);
                ConvenioSessao(amil[n % amil.Length], marcos, dia, ModalidadeAtendimento.Consulta, n % 2 == 0 ? Especialidade.Psiquiatria : Especialidade.Geriatria);
                ConvenioSessao(unimed[(n + 1) % unimed.Length], marcos, dia, ModalidadeAtendimento.Consulta);
            }
            // Bianca: acupuntura com eletro particular às segundas, quartas e sextas.
            if (dia.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Wednesday or DayOfWeek.Friday)
                Particular(particulares[(n + 1) % particulares.Length], bianca, dia, ModalidadeAtendimento.AcupunturaComEletro);
        }
        db.SaveChanges();
        Conta("sessões realizadas", atendimentosDasSessoes.Count);

        // ===== Um pacote vendido no crédito parcelado em 3 vezes (a agenda de recebíveis do cartão) =====
        var vendaPacote = db.Add(new LancamentoFinanceiro
        {
            Data = mesPassado.AddDays(4), Tipo = TipoLancamento.Entrada, Valor = 1_500m, Status = StatusLancamento.Realizado,
            DataPagamento = mesPassado.AddDays(4), Descricao = $"Pacote de 10 sessões de acupuntura — {particulares[4].Nome}",
            FormaPagamento = FormaPagamento.CartaoCredito, Adquirente = "Stone", Bandeira = "Visa",
            ModalidadeCartao = ModalidadeCartao.CreditoParcelado, Parcelas = 3, TaxaPercentual = 4.89m, ValorTaxa = 73.35m,
            PrevisaoRecebimento = mesPassado.AddDays(34), CategoriaFinanceiraId = cPacotes, PacienteId = particulares[4].Id,
            CriadoPor = Marca, DocumentoReferencia = "Teste UX"
        }).Entity;
        db.SaveChanges();
        for (var i = 1; i <= 3; i++)
        {
            var previsao = mesPassado.AddDays(34).AddMonths(i - 1);
            db.Add(new ParcelaRecebivelCartao
            {
                LancamentoFinanceiroId = vendaPacote.Id, Numero = i, Previsao = previsao,
                Bruto = i == 3 ? 500m : 500m, Taxa = i == 3 ? 24.45m : 24.45m,
                RecebidoEm = previsao < hoje ? previsao : null
            });
        }
        Conta("parcelas do cartão", 3);

        // ===== Seis meses de caixa (o que não vem das sessões) =====
        for (var i = 5; i >= 0; i--)
        {
            var mes = inicioMes.AddMonths(-i);
            decimal V(double baseValor) => Math.Round((decimal)(baseValor * (0.92 + rnd.NextDouble() * 0.16)), 2);
            void L(int categoria, TipoLancamento tipo, decimal valor, int dia, string descricao, string? contraparte = null, FormaPagamento forma = FormaPagamento.Pix)
            {
                var data = mes.AddDays(Math.Min(dia, DateTime.DaysInMonth(mes.Year, mes.Month)) - 1);
                var previsto = data > hoje;
                db.Add(new LancamentoFinanceiro
                {
                    Data = data, Tipo = tipo, Valor = valor, Descricao = descricao, Contraparte = contraparte,
                    Status = previsto ? StatusLancamento.Previsto : StatusLancamento.Realizado,
                    DataPagamento = previsto ? null : data, DataVencimento = data, ValorOriginalObrigacao = valor,
                    FormaPagamento = previsto ? null : forma, CategoriaFinanceiraId = categoria, CriadoPor = Marca
                });
                Conta(previsto ? "contas do mês a vencer" : "movimentos de caixa já feitos");
            }
            // Os meses antes das sessões fictícias também têm receita, para a tendência da Direção não começar do zero.
            if (i >= 2)
            {
                L(cParticular, TipoLancamento.Entrada, V(14_000), 28, "Sessões particulares recebidas no balcão", forma: FormaPagamento.Pix);
                L(cConvenios, TipoLancamento.Entrada, V(9_500), 10, $"Unimed Costa do Sol — demonstrativo {mes.AddMonths(-1):MM/yyyy}", "Unimed Costa do Sol", FormaPagamento.Convenio);
                L(cConvenios, TipoLancamento.Entrada, V(3_200), 20, $"Amil — demonstrativo {mes.AddMonths(-1):MM/yyyy}", "Amil", FormaPagamento.Convenio);
                L(cPacotes, TipoLancamento.Entrada, V(2_400), 15, "Venda de pacotes de acupuntura");
            }
            L(cFolha, TipoLancamento.Saida, V(11_800), 5, "Folha de pagamento da equipe", forma: FormaPagamento.Transferencia);
            L(cAluguel, TipoLancamento.Saida, 6_500m, 10, "Aluguel das salas", "Imobiliária Exemplo (fictícia)", FormaPagamento.Boleto);
            L(cImpostos, TipoLancamento.Saida, V(3_100), 20, $"DAS do Simples Nacional — {mes.AddMonths(-1):MM/yyyy}", "Receita Federal", FormaPagamento.Boleto);
            L(cInsumos, TipoLancamento.Saida, V(2_300), 15, "Agulhas e material descartável", "Distribuidora Ponto Zen (fictícia)", FormaPagamento.Boleto);
            L(cUtilidades, TipoLancamento.Saida, V(880), 12, "Energia elétrica", "Concessionária de energia (fictícia)", FormaPagamento.Boleto);
            L(cUtilidades, TipoLancamento.Saida, 329.90m, 8, "Internet e telefone", "Operadora (fictícia)", FormaPagamento.Boleto);
            L(cServicos, TipoLancamento.Saida, 1_200m, 5, "Honorários do contador", "Contabilidade Exemplo (fictícia)");
            if (mes.Month % 2 == 0) L(cMarketing, TipoLancamento.Saida, V(1_500), 18, "Anúncios nas redes sociais", "Agência Exemplo (fictícia)", FormaPagamento.CartaoCredito);
            // Repasse dos meses antigos já pago aos profissionais (os dois últimos meses ficam para o Repasse apurar).
            if (i >= 2)
            {
                L(cRepasse, TipoLancamento.Saida, V(5_200), 7, $"Repasse {helena.NomeCurto} — {mes.AddMonths(-1):MM/yyyy}", helena.Nome, FormaPagamento.Pix);
                L(cRepasse, TipoLancamento.Saida, V(2_100), 7, $"Repasse {marcos.NomeCurto} — {mes.AddMonths(-1):MM/yyyy}", marcos.Nome, FormaPagamento.Pix);
                L(cRepasse, TipoLancamento.Saida, V(1_400), 7, $"Repasse {bianca.NomeCurto} — {mes.AddMonths(-1):MM/yyyy}", bianca.Nome, FormaPagamento.Pix);
            }
        }
        db.SaveChanges();

        // ===== Contas em aberto avulsas (vencidas, desta semana e futuras) =====
        void Aberta(TipoLancamento tipo, string descricao, decimal valor, int diasAteVencer, int categoria,
            string? contraparte = null, string? documento = null, Paciente? paciente = null)
        {
            var venc = hoje.AddDays(diasAteVencer);
            db.Add(new LancamentoFinanceiro
            {
                Data = venc < hoje ? venc : hoje, DataVencimento = venc, Tipo = tipo, Descricao = descricao, Valor = valor,
                Status = StatusLancamento.Previsto, CategoriaFinanceiraId = categoria, Contraparte = contraparte,
                DocumentoReferencia = documento, PacienteId = paciente?.Id, ValorOriginalObrigacao = valor, CriadoPor = Marca
            });
            Conta(tipo == TipoLancamento.Saida ? "contas a pagar avulsas" : "contas a receber avulsas");
        }
        Aberta(TipoLancamento.Saida, "Manutenção do ar-condicionado", 640m, -4, cServicos, "Clima Frio Serviços (fictícia)", "OS 1187");
        Aberta(TipoLancamento.Saida, "Fornecedor de agulhas — pedido extra", 1_874.30m, -1, cInsumos, "Distribuidora Ponto Zen (fictícia)", "NF 48213");
        Aberta(TipoLancamento.Saida, "Conserto da maca elétrica", 980m, 0, cServicos, "MedTec Assistência (fictícia)");
        Aberta(TipoLancamento.Saida, "Lavanderia — enxoval de dezembro", 412.50m, 3, cServicos, "Lavanderia Bem-Estar (fictícia)");
        Aberta(TipoLancamento.Saida, "13º salário — 2ª parcela", 5_900m, -1, cFolha, null, "Folha 13º");
        Aberta(TipoLancamento.Saida, "Seguro do consultório", 2_310m, 12, cServicos, "Seguradora Horizonte (fictícia)", "Apólice 77-0912");
        Aberta(TipoLancamento.Saida, "IPTU 2027 — cota única", 1_960m, 30, cImpostos, "Prefeitura", "Carnê 2027");
        Aberta(TipoLancamento.Saida, "Anuidade do conselho regional", 735.80m, 45, cImpostos, "Conselho Regional", "Boleto anuidade");
        Aberta(TipoLancamento.Entrada, "Sublocação da sala 2 — dezembro", 1_500m, -6, cOutrasEntradas, "Fisioterapeuta parceira (fictícia)", "Contrato 04/2026");
        Aberta(TipoLancamento.Entrada, "Palestra em empresa parceira", 1_800m, 18, cOutrasEntradas, "Metalúrgica Serra Azul (fictícia)", "Contrato 15/2026");
        Aberta(TipoLancamento.Entrada, "Pacote de 10 sessões — 2ª parcela", 600m, 5, cPacotes, paciente: particulares[2]);
        Aberta(TipoLancamento.Entrada, "Pacote de 10 sessões — 3ª parcela", 600m, 35, cPacotes, paciente: particulares[2]);
        Aberta(TipoLancamento.Entrada, "Reembolso de glosa revertida", 1_120m, 9, cConvenios, "Unimed Costa do Sol", "Recurso 2026/0412");

        // Um parcelamento a pagar em 3 vezes.
        var grupo = Guid.NewGuid();
        for (var i = 0; i < 3; i++)
        {
            var venc = hoje.AddDays(6).AddMonths(i);
            var valor = i == 0 ? 1_066.68m : 1_066.66m;
            db.Add(new LancamentoFinanceiro
            {
                Data = hoje, DataVencimento = venc, Tipo = TipoLancamento.Saida, Descricao = "Cadeiras da sala de espera", Valor = valor,
                Status = StatusLancamento.Previsto, Contraparte = "Móveis Conforto (fictícia)", DocumentoReferencia = "Pedido 3390",
                CategoriaFinanceiraId = cServicos, GrupoParcelamento = grupo, NumeroParcelaConta = i + 1, TotalParcelasConta = 3,
                ValorOriginalObrigacao = valor, CriadoPor = Marca
            });
        }
        Conta("parcelas a pagar", 3);
        db.SaveChanges();

        // Contas fixas (moldes): o "Gerar fixas" cria as próximas.
        db.AddRange(
            new LancamentoRecorrente
            {
                Descricao = "Mensalidade do software da clínica", Tipo = TipoLancamento.Saida, Valor = 349.90m,
                Periodicidade = PeriodicidadeRecorrencia.Mensal, PrimeiroVencimento = inicioMes.AddMonths(1).AddDays(4),
                CategoriaFinanceiraId = cServicos, CriadoPor = Marca
            },
            new LancamentoRecorrente
            {
                Descricao = "Limpeza terceirizada", Tipo = TipoLancamento.Saida, Valor = 890m,
                Periodicidade = PeriodicidadeRecorrencia.Quinzenal, PrimeiroVencimento = hoje.AddDays(4),
                CategoriaFinanceiraId = cServicos, CriadoPor = Marca
            },
            new LancamentoRecorrente
            {
                Descricao = "Sublocação da sala 2 — fisioterapeuta parceira", Tipo = TipoLancamento.Entrada, Valor = 1_500m,
                Periodicidade = PeriodicidadeRecorrencia.Mensal, PrimeiroVencimento = inicioMes.AddMonths(1).AddDays(9),
                CategoriaFinanceiraId = cOutrasEntradas, CriadoPor = Marca
            });
        Conta("contas fixas", 3);
        db.SaveChanges();

        // ===== Estoque =====
        ItemEstoque Item(string codigo, string nome, string unidade, decimal minimo, GrupoEstoque grupoItem, UsoEstoque uso,
            string local, bool lote = false, bool validade = false, string? compra = null, decimal fator = 1m)
            => db.Add(new ItemEstoque
            {
                CodigoInterno = codigo, Nome = nome + " (teste)", Unidade = unidade, EstoqueMinimo = minimo, Grupo = grupoItem, Uso = uso,
                LocalArmazenamento = local, ExigirLote = lote, ExigirValidade = validade, UnidadeCompra = compra, FatorCompra = fator,
                Ativo = true, CriadoPor = Marca
            }).Entity;
        var ag30 = Item("TX-AG2530", "Agulha 0,25 × 30 mm", "un", 300, GrupoEstoque.MaterialAssistencial, UsoEstoque.Procedimentos, "Armário 1", true, true, "cx", 100);
        var ag40 = Item("TX-AG2540", "Agulha 0,25 × 40 mm", "un", 200, GrupoEstoque.MaterialAssistencial, UsoEstoque.Procedimentos, "Armário 1", true, true, "cx", 100);
        var algodao = Item("TX-ALG500", "Algodão hidrófilo 500 g", "pct", 4, GrupoEstoque.MaterialAssistencial, UsoEstoque.Ambos, "Almoxarifado");
        var alcool = Item("TX-ALC70", "Álcool 70% — 1 L", "fr", 6, GrupoEstoque.HigieneLimpeza, UsoEstoque.Ambos, "Almoxarifado", true, true);
        var luvas = Item("TX-LUVM", "Luvas de procedimento M", "par", 100, GrupoEstoque.ProtecaoIndividual, UsoEstoque.Ambos, "Armário 2", compra: "cx", fator: 50);
        var eletrodo = Item("TX-ELE", "Eletrodo autoadesivo 5 × 5 cm", "un", 20, GrupoEstoque.MaterialAssistencial, UsoEstoque.Procedimentos, "Gaveta do eletroestimulador", true, true);
        var moxa = Item("TX-MOXA", "Moxa em bastão", "un", 10, GrupoEstoque.MaterialAssistencial, UsoEstoque.Procedimentos, "Armário 1");
        db.SaveChanges();
        Conta("itens de estoque", 7);

        void M(ItemEstoque item, TipoMovimentoEstoque tipo, decimal qtd, DateOnly data, decimal custo, string? lote = null, DateOnly? validade = null,
            string? obs = null, int? atendimentoId = null, int? pacienteId = null, bool? paraCima = null, string? fornecedor = null, string? documento = null)
        {
            db.Add(new MovimentoEstoque
            {
                ItemEstoqueId = item.Id, Tipo = tipo, Quantidade = qtd, Data = data, CustoUnitario = custo, Lote = lote, Validade = validade,
                Observacao = obs, AtendimentoId = atendimentoId, PacienteId = pacienteId, AjusteParaCima = paraCima, Fornecedor = fornecedor,
                DocumentoEntrada = documento,
                DestinoConsumo = tipo == TipoMovimentoEstoque.Saida
                    ? (atendimentoId is not null ? DestinoConsumoEstoque.Procedimento : DestinoConsumoEstoque.Rotina)
                    : DestinoConsumoEstoque.NaoInformado,
                CriadoPor = Marca, CriadoEm = data.ToDateTime(new TimeOnly(10, 0))
            });
            Conta("movimentos de estoque");
        }
        var entrada = mesPassado.AddDays(-5);
        M(ag30, TipoMovimentoEstoque.Entrada, 2_000, entrada, 0.32m, "LT-2611", hoje.AddMonths(18), fornecedor: "Distribuidora Ponto Zen (fictícia)", documento: "NF 1042");
        M(ag40, TipoMovimentoEstoque.Entrada, 800, entrada, 0.34m, "LT-2612", hoje.AddMonths(18), fornecedor: "Distribuidora Ponto Zen (fictícia)", documento: "NF 1042");
        M(algodao, TipoMovimentoEstoque.Entrada, 12, entrada, 14.90m);
        M(alcool, TipoMovimentoEstoque.Entrada, 10, entrada.AddDays(-60), 9.80m, "AL-0425", hoje.AddDays(20));
        M(luvas, TipoMovimentoEstoque.Entrada, 500, entrada, 0.42m);
        M(eletrodo, TipoMovimentoEstoque.Entrada, 60, entrada.AddDays(-150), 1.15m, "EL-0918", hoje.AddDays(-12));
        M(moxa, TipoMovimentoEstoque.Entrada, 30, entrada, 3.60m);
        db.SaveChanges();
        // Consumo nas sessões de acupuntura (o custo por sessão sai daqui): uma a cada três.
        var k = 0;
        foreach (var (a, p) in atendimentosDasSessoes.Where(s => s.A.Modalidade is ModalidadeAtendimento.AcupunturaSimples or ModalidadeAtendimento.AcupunturaComEletro))
        {
            if (k++ % 3 != 0) continue;
            M(ag30, TipoMovimentoEstoque.Saida, 20, a.Data, 0.32m, "LT-2611", atendimentoId: a.Id, pacienteId: p.Id);
            M(algodao, TipoMovimentoEstoque.Saida, 0.1m, a.Data, 14.90m, atendimentoId: a.Id, pacienteId: p.Id);
            if (a.Modalidade == ModalidadeAtendimento.AcupunturaComEletro && k % 2 == 0)
                M(eletrodo, TipoMovimentoEstoque.Saida, 2, a.Data, 1.15m, "EL-0918", atendimentoId: a.Id, pacienteId: p.Id);
        }
        M(luvas, TipoMovimentoEstoque.Saida, 420, hoje.AddDays(-3), 0.42m, obs: "Rotina da enfermagem no mês");
        M(alcool, TipoMovimentoEstoque.Saida, 5, hoje.AddDays(-9), 9.80m, "AL-0425");
        M(moxa, TipoMovimentoEstoque.Perda, 3, hoje.AddDays(-8), 3.60m, obs: "Bastões úmidos — vazamento no armário 1");
        M(ag40, TipoMovimentoEstoque.Ajuste, 20, hoje.AddDays(-2), 0.34m, paraCima: false, obs: "Inventário: contadas 20 a menos que o sistema");
        db.SaveChanges();

        db.Add(new ConfiguracaoGlobal { Chave = Chave, Valor = $"{DateTime.Now:yyyy-MM-dd HH:mm} · {Marca}" });
        db.SaveChanges();
        return string.Join("; ", contagem.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}"));
    }

    private static string NomeDa(ModalidadeAtendimento m) => m switch
    {
        ModalidadeAtendimento.AcupunturaSimples => "Sessão de acupuntura",
        ModalidadeAtendimento.AcupunturaComEletro => "Acupuntura com eletro",
        ModalidadeAtendimento.BsvComAcupuntura => "BSV com acupuntura",
        ModalidadeAtendimento.BsvApenas => "BSV",
        _ => "Consulta particular",
    };

    private static string NomeDo(TipoCodigo t) => t switch
    {
        TipoCodigo.Acupuntura => "acupuntura",
        TipoCodigo.Eletroacupuntura => "eletroacupuntura",
        TipoCodigo.Bsv => "BSV",
        TipoCodigo.ConsultaEspecialidade => "consulta de especialidade",
        _ => "consulta",
    };
}

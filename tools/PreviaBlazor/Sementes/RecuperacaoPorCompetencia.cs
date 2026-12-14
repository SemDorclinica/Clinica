// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// "Recuperação por competência" (Centro de comando do Gerente): a Unimed Costa do Sol no mês
/// passado com uma guia de cada situação — recebida e conferida, recebida abaixo da tabela,
/// a receber lançada, glosada, enviada no prazo, enviada e esquecida (sem explicação) e uma sem
/// baixa — mais três guias pagas há quatro meses, para o prazo sair do HISTÓRICO e não da
/// referência fixa. Os lotes levam números 9xxx para não colidir com as outras sementes; o
/// preço vem da semente de Preços (Unimed Padrão, acupuntura).
/// </summary>
public sealed class SementeRecuperacaoPorCompetencia : ISemente
{
    public int Ordem => 110;

    public void Semear(ClinicaDbContext db)
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var mes = new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-1);
        var antigo = mes.AddMonths(-3);

        var loteAntigo = Lote(9101, antigo.AddDays(20), StatusLoteTiss.Processado);
        var loteDoMes = Lote(9102, mes.AddDays(25), StatusLoteTiss.Enviado);
        var loteParado = Lote(9103, mes.AddDays(-25), StatusLoteTiss.Enviado);
        var loteNaoEnviado = Lote(9104, mes.AddDays(26), StatusLoteTiss.Gerado);
        db.SaveChanges();

        // Histórico: pagas 30, 32 e 35 dias depois da baixa → prazo de 32 dias.
        Guia("Telma Prévia Arruda", "0 400 000000001 0", antigo.AddDays(2), "RC-H-001", loteAntigo, pagoEm: 30, valor: 152m);
        Guia("Otávio Prévia Sales", "0 400 000000002 0", antigo.AddDays(5), "RC-H-002", loteAntigo, pagoEm: 32, valor: 152m);
        Guia("Lúcia Prévia Neves", "0 400 000000003 0", antigo.AddDays(8), "RC-H-003", loteAntigo, pagoEm: 35, valor: 152m);

        // A competência (mês passado).
        Guia("Renata Prévia Lopes", "0 400 000000101 0", mes.AddDays(1), "RC-0101", loteParado, pagoEm: 28, valor: 152m, conciliar: true);
        Guia("Bruno Prévia Coelho", "0 400 000000102 0", mes.AddDays(2), "RC-0102", loteParado, pagoEm: 31, valor: 120m);
        Guia("Clara Prévia Mota", "0 400 000000103 0", mes.AddDays(3), "RC-0103", loteDoMes, previsto: 152m);
        var glosada = Guia("Diego Prévia Prado", "0 400 000000104 0", mes.AddDays(4), "RC-0104", loteDoMes);
        glosada.Glosa = StatusGlosa.Glosada;
        glosada.DataGlosa = hoje.AddDays(-5);
        glosada.MotivoGlosa = "1001 — número da carteira inválido (fictício)";
        glosada.DataLimiteRecurso = hoje.AddDays(25);
        Guia("Elisa Prévia Rocha", "0 400 000000105 0", mes.AddDays(20), "RC-0105", loteDoMes);
        // Baixada no começo do mês, enviada num lote antigo e esquecida: passa do prazo.
        var esquecida = Guia("Fábio Prévia Dias", "0 400 000000106 0", mes.AddDays(0), "RC-0106", loteParado);
        esquecida.DataBaixa = mes.AddDays(-28);
        Guia("Gina Prévia Tavares", "0 400 000000107 0", mes.AddDays(26), "RC-0107", loteNaoEnviado);
        Guia("Hugo Prévia Lima", "0 400 000000108 0", mes.AddDays(27), numero: null, lote: null, baixada: false);
        db.SaveChanges();

        LoteTiss Lote(int numero, DateOnly geracao, StatusLoteTiss status)
        {
            var lote = new LoteTiss
            {
                Numero = numero, DataGeracao = geracao, RegistroAnsOperadora = "302953", ConvenioCodigo = "UnimedPadrao", Status = status,
                DataEnvio = status == StatusLoteTiss.Gerado ? null : geracao.AddDays(1),
                ProtocoloOperadora = status == StatusLoteTiss.Gerado ? null : $"PREVIA-{numero}"
            };
            db.Add(lote);
            return lote;
        }

        CodigoFaturamento Guia(string nome, string carteira, DateOnly dia, string? numero, LoteTiss? lote,
            int? pagoEm = null, decimal? valor = null, decimal? previsto = null, bool conciliar = false, bool baixada = true)
        {
            var paciente = new Paciente { Nome = nome, Convenio = Convenio.UnimedPadrao, ConvenioCodigo = "UnimedPadrao", Carteirinha = carteira };
            db.Add(paciente);
            db.SaveChanges();
            var atendimento = new Atendimento { PacienteId = paciente.Id, Data = dia, Modalidade = ModalidadeAtendimento.AcupunturaSimples, RealizadoEm = dia.ToDateTime(new TimeOnly(9, 0)) };
            var codigo = new CodigoFaturamento
            {
                Tipo = TipoCodigo.Acupuntura, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia,
                Status = baixada ? StatusCodigo.Baixado : StatusCodigo.Aberto,
                DataBaixa = baixada ? dia : null, NumeroGuiaReal = numero, Lote = lote
            };
            atendimento.Codigos.Add(codigo);
            db.Add(atendimento);
            db.SaveChanges();

            if (pagoEm is { } dias && valor is { } v)
            {
                var pagamento = dia.AddDays(dias);
                db.Add(new LancamentoFinanceiro
                {
                    Data = dia, Tipo = TipoLancamento.Entrada, Valor = v, Descricao = $"Unimed — guia {numero} (prévia)",
                    Status = StatusLancamento.Realizado, DataPagamento = pagamento, DataVencimento = pagamento,
                    CodigoFaturamentoId = codigo.Id, AtendimentoId = atendimento.Id, PacienteId = paciente.Id, ConvenioCodigo = "UnimedPadrao",
                    ConciliadoEm = conciliar ? pagamento.ToDateTime(new TimeOnly(10, 0)) : null,
                    IdBancario = conciliar ? $"PREVIA-OFX-{numero}" : null
                });
            }
            if (previsto is { } p)
            {
                db.Add(new LancamentoFinanceiro
                {
                    Data = dia, Tipo = TipoLancamento.Entrada, Valor = p, Descricao = $"Unimed — guia {numero} (prévia)",
                    Status = StatusLancamento.Previsto, DataVencimento = hoje.AddDays(10),
                    CodigoFaturamentoId = codigo.Id, AtendimentoId = atendimento.Id, PacienteId = paciente.Id, ConvenioCodigo = "UnimedPadrao"
                });
            }
            return codigo;
        }
    }
}

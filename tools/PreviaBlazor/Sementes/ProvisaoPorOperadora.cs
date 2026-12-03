// Dados FICTÍCIOS da prévia — nenhuma pessoa real.
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// O que a aba "A receber das operadoras" (Produção) precisa além das sessões que as outras sementes já
/// lançam: a perda esperada cadastrada para DUAS operadoras (a terceira fica "não cadastrada", para o
/// aviso aparecer) e depósitos de operadora em meses PASSADOS — nunca no mês corrente, para não mexer
/// no caixa do dia nem nos números do mês das outras telas. Não cria paciente, horário nem sessão.
/// </summary>
public sealed class SementeProvisaoPorOperadora : ISemente
{
    public int Ordem => 107;

    public void Semear(ClinicaDbContext db)
    {
        var parametros = new ParametrosService(new ClinicaRepositorio(db));
        parametros.DefinirPerdaEsperadaAsync(nameof(Convenio.UnimedPadrao), 8m).GetAwaiter().GetResult();
        parametros.DefinirPerdaEsperadaAsync(nameof(Convenio.Amil), 12.5m).GetAwaiter().GetResult();

        var mes = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        void Deposito(string convenio, int mesesAtras, int dia, decimal valor, string? referencia)
        {
            var quando = mes.AddMonths(-mesesAtras).AddDays(dia - 1);
            db.Add(new LancamentoFinanceiro
            {
                Data = quando, DataPagamento = quando, Tipo = TipoLancamento.Entrada, Status = StatusLancamento.Realizado,
                FormaPagamento = FormaPagamento.Convenio, Convenio = Enum.Parse<Convenio>(convenio), ConvenioCodigo = convenio,
                Descricao = LeituraDaProvisao.DescricaoDoDeposito(convenio), Valor = valor, DocumentoReferencia = referencia, CriadoPor = "Prévia"
            });
        }

        Deposito(nameof(Convenio.UnimedPadrao), 3, 12, 420m, "Demonstrativo 0931");
        Deposito(nameof(Convenio.UnimedPadrao), 1, 18, 385.5m, "Demonstrativo 1107");
        Deposito(nameof(Convenio.Amil), 2, 7, 210m, null);
        Deposito(nameof(Convenio.Petrobras), 1, 25, 150m, "GRD 5521");
        db.SaveChanges();
    }
}

// Dados FICTÍCIOS da prévia — nenhuma pessoa real, nenhuma carteira real, CPF gerado, código do prestador inventado.
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;

namespace PreviaBlazor.Sementes;

/// <summary>
/// DUAS GUIAS DA SULAMÉRICA PENDENTES (dez/2026), para fotografar a baixa com o TOKEN do paciente antes de o
/// envio dela ser ligado: a CONSULTA (guia de consulta, só a confirmação) e a ACUPUNTURA (SP/SADT, com a senha).
/// Só aparecem conferidas porque a prévia registra <c>EnvioTissLigadoNaPrevia</c> com o registro ANS da SulAmérica
/// (Program.cs); no app ela continua desligada. O convênio é o "Sul América Saúde" que outras sementes já criam
/// (família Personalizado): aqui ele ganha o registro ANS da operadora (dado público), que é como o sistema a reconhece.
/// </summary>
public sealed class SementeGuiaSulAmericaNaBaixa : ISemente
{
    private const string Codigo = "SulAmericaPrevia";

    public int Ordem => 105;

    public void Semear(ClinicaDbContext db)
    {
        var convenio = db.Set<ConvenioCadastro>().FirstOrDefault(c => c.Codigo == Codigo);
        if (convenio is null)
            db.Add(convenio = new ConvenioCadastro { Codigo = Codigo, Nome = "Sul América Saúde", Familia = Convenio.Personalizado, Ativo = true });
        convenio.RegistroAnsOperadora = OperadorasTiss.SulAmerica.RegistroAns;
        // O código do prestador na SulAmérica é cadastrado pela clínica; este é inventado.
        db.Add(new ConfiguracaoGlobal { Chave = CredenciaisTissService.ChaveCodigoPrestador(Codigo), Valor = "999000111" });
        db.Add(new PrecoConvenio { ConvenioCodigo = Codigo, Tipo = TipoCodigo.Consulta, Valor = 120m, CriadoPor = "Prévia", Observacoes = "Consulta — valor de exemplo" });
        db.Add(new PrecoConvenio { ConvenioCodigo = Codigo, Tipo = TipoCodigo.Acupuntura, Valor = 91.41m, CriadoPor = "Prévia", Observacoes = "Acupuntura — valor de exemplo" });
        db.SaveChanges();
        new ConvenioCatalogoService(new ClinicaRepositorio(db)).RecarregarCacheAsync().GetAwaiter().GetResult();

        var dia = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        var profissional = new Profissional
        {
            Nome = "Dra. Íris Prévia Torres", NomeCurto = "Dra. Íris Torres", ConselhoProfissional = "06", NumeroConselho = "520002",
            UfConselho = "35", Cbos = "225105", Cpf = CpfFicticio("390533447"), Ativo = true
        };
        db.Add(profissional);
        db.SaveChanges();

        Guia("Marta Quintela Rios", "0001 2345 6789 0012", "(11) 98111-0901", new DateOnly(1981, 6, 14), ModalidadeAtendimento.Consulta, TipoCodigo.Consulta, new TimeOnly(9, 0));
        Guia("Caio Lemos Barreto", "0001 2345 6789 0034", "(11) 98111-0902", new DateOnly(1969, 11, 2), ModalidadeAtendimento.AcupunturaSimples, TipoCodigo.Acupuntura, new TimeOnly(9, 40));

        void Guia(string nome, string carteira, string telefone, DateOnly nascimento, ModalidadeAtendimento modalidade, TipoCodigo tipo, TimeOnly hora)
        {
            var paciente = new Paciente
            {
                Nome = nome, Convenio = Convenio.Personalizado, ConvenioCodigo = Codigo, Carteirinha = carteira,
                ValidadeCarteirinha = dia.AddDays(400), Telefone = telefone,
                DataNascimento = nascimento
            };
            db.Add(paciente);
            db.SaveChanges();
            var marcado = dia.ToDateTime(hora);
            var atendimento = new Atendimento { PacienteId = paciente.Id, Data = dia, Modalidade = modalidade, RealizadoEm = marcado.AddMinutes(32) };
            db.Add(atendimento);
            db.SaveChanges();
            db.Add(new Agendamento
            {
                PacienteId = paciente.Id, ProfissionalId = profissional.Id, AtendimentoId = atendimento.Id, DataHora = marcado,
                DuracaoMinutos = 30, ModalidadePrevista = modalidade, ModalidadeCodigo = modalidade.ToString(),
                Status = StatusAgendamento.Realizado, CriadoPor = "recepcao", CriadoEm = marcado.AddDays(-4),
                InicioAtendimentoEm = marcado.AddMinutes(4), FimAtendimentoEm = marcado.AddMinutes(32)
            });
            db.Add(new CodigoFaturamento { AtendimentoId = atendimento.Id, Tipo = tipo, Ordem = OrdemCodigo.Primeiro, DataPrevistaFaturamento = dia });
            db.SaveChanges();
        }
    }

    /// <summary>Um CPF com os dígitos verificadores certos a partir de nove dígitos inventados.</summary>
    private static string CpfFicticio(string nove)
    {
        int Dv(string n, int peso) { var s = n.Select((c, i) => (c - '0') * (peso - i)).Sum() % 11; return s < 2 ? 0 : 11 - s; }
        var d1 = Dv(nove, 10);
        return nove + d1 + Dv(nove + d1, 11);
    }
}

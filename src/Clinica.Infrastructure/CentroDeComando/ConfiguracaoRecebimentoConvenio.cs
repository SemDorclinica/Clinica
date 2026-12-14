using Clinica.Domain.Entities.CentroDeComando;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Clinica.Infrastructure.CentroDeComando;

/// <summary>
/// A tabela NOVA <c>RecebimentosConvenio</c> (centro de comando, dez/2026). Aditiva: nenhuma
/// FK para tabela existente, então criar e remover não encosta em nada do Financeiro.
///
/// Para ligar no modelo, o <c>ClinicaDbContext.OnModelCreating</c> chama
/// <see cref="Aplicar"/> (uma linha, do dono do branch) e a migration aditiva cria a tabela.
/// </summary>
public sealed class ConfiguracaoRecebimentoConvenio : IEntityTypeConfiguration<RecebimentoConvenio>
{
    public const string Tabela = "RecebimentosConvenio";

    public static void Aplicar(ModelBuilder b) => b.ApplyConfiguration(new ConfiguracaoRecebimentoConvenio());

    public void Configure(EntityTypeBuilder<RecebimentoConvenio> e)
    {
        e.ToTable(Tabela);
        e.HasKey(x => x.Id);
        e.Property(x => x.ConvenioCodigo).HasMaxLength(40).IsRequired();
        e.Property(x => x.ConvenioNome).HasMaxLength(120).IsRequired();
        e.Property(x => x.Valor).HasPrecision(14, 2);
        e.Property(x => x.Descontos).HasPrecision(14, 2);
        e.Property(x => x.ComprovanteReferencia).HasMaxLength(120);
        e.Property(x => x.ComprovanteArquivoNome).HasMaxLength(200);
        e.Property(x => x.Observacao).HasMaxLength(500);
        e.Property(x => x.JustificativaDuplicidade).HasMaxLength(500);
        e.Property(x => x.RegistradoPor).HasMaxLength(80).IsRequired();
        e.Property(x => x.RegistradoEm).HasColumnType("timestamp without time zone");
        e.Property(x => x.CanceladoPor).HasMaxLength(80);
        e.Property(x => x.CanceladoEm).HasColumnType("timestamp without time zone");
        e.Property(x => x.MotivoCancelamento).HasMaxLength(500);

        // O clique duplo (ou duas máquinas ao mesmo tempo) bate aqui: mesmo convênio, dia e
        // valor só se repetem com Sequencia nova, que só o registro JUSTIFICADO recebe.
        e.HasIndex(x => new { x.ConvenioCodigo, x.DataRecebimento, x.Valor, x.Sequencia })
            .IsUnique()
            .HasFilter("\"CanceladoEm\" IS NULL");
        e.HasIndex(x => x.Competencia);
        e.HasIndex(x => x.DataRecebimento);
    }
}

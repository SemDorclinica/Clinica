using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Clinica.Application.Modelos;
using Clinica.Application.Formatacao;

namespace Clinica.Desktop.Alertas;

/// <summary>Janela de aviso exibida na abertura e nos lembretes recorrentes, listando as baixas pendentes.</summary>
public partial class AvisoPendenciasWindow : Window
{
    public AvisoPendenciasWindow(IReadOnlyList<PendenciaCodigo> pendencias)
    {
        InitializeComponent();
        Lista.ItemsSource = pendencias;

        var atrasadas = pendencias.Count(p => p.DiasEmAtraso > 0);
        TxtResumo.Text = atrasadas > 0
            ? $"Ao abrir o sistema {Plural.Palavra(pendencias.Count, "foi encontrada", "foram encontradas")} {Plural.Contar(pendencias.Count, "pendência", "pendências")} — {Plural.Contar(atrasadas, "já atrasada", "já atrasadas")}. Dê baixa assim que possível para não perder o faturamento."
            : $"Ao abrir o sistema {Plural.Palavra(pendencias.Count, "foi encontrada", "foram encontradas")} {Plural.Contar(pendencias.Count, "pendência", "pendências")} para faturar hoje.";
    }

    private void Fechar_Click(object sender, RoutedEventArgs e) => Close();
}

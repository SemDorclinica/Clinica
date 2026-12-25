using System.Globalization;
using Clinica.Application.Abstracoes;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Domain.Regras;
using Clinica.Application.Formatacao;

namespace Clinica.Application.Servicos;

/// <summary>
/// O que a tela de CONFIGURAÇÕES do Gerente decide, fora do Razor (out/2026, migração para
/// Blazor). Era tudo do <c>ConfiguracoesViewModel</c>, do <c>CamposPersonalizadosViewModel</c>
/// e do <c>ModelosTermoViewModel</c> do WPF — onde o <c>dotnet test</c> não alcança. Aqui mora:
/// a leitura e a recusa de cada bloco (com as MESMAS frases do WPF), as frases de situação
/// (publicação, tela do paciente, conclusão, backup) e a regra dos SEGREDOS — a
/// senha do SMTP e a chave secreta do armazenamento nunca voltam para a tela, e campo vazio
/// no Salvar quer dizer MANTER o gravado (a regra do token do SMS, <c>ConfiguracaoSmsNaTela</c>).
/// Os prazos do faturamento e os dados da clínica não estão aqui: são os MESMOS de
/// <see cref="ConfiguracoesFaturamentoNaTela"/>, para a mesma regra não existir duas vezes.
/// </summary>
public static class ConfiguracoesDaClinicaNaTela
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    // ============================ Básico ============================

    /// <summary>O <c>TentarLerInteiro</c> do WPF: inteiro dentro da faixa, espaço nas pontas aceito.</summary>
    public static bool TentarLerInteiro(string? texto, int minimo, int maximo, out int valor)
        => int.TryParse(texto?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out valor)
           && valor >= minimo && valor <= maximo;

    public static string? Limpar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    // ============================ A clínica ============================

    /// <summary>
    /// O tipo deduzido da chave Pix, dito ao lado dela. Era calculado no WPF e NENHUMA tela o
    /// mostrava (a aba usava o componente do shell, sem ele) — campo calculado sem leitor. CPF
    /// e celular têm os mesmos onze dígitos: mostrar a dedução faz o erro aparecer no CADASTRO,
    /// e não no extrato do mês que vem.
    /// </summary>
    public static string TipoDaChavePix(string? chave) => string.IsNullOrWhiteSpace(chave)
        ? "Sem chave cadastrada — o sistema não consegue gerar código Pix."
        : PixService.Classificar(chave) switch
        {
            TipoChavePix.Cpf => "Reconhecida como CPF.",
            TipoChavePix.Cnpj => "Reconhecida como CNPJ.",
            TipoChavePix.Email => "Reconhecida como e-mail.",
            TipoChavePix.Telefone => "Reconhecida como telefone.",
            TipoChavePix.Aleatoria => "Reconhecida como chave aleatória.",
            _ => "Formato não reconhecido — confira antes de usar."
        };

    // ============================ Operação ============================

    /// <summary>
    /// Jornada, recall e carimbadora, com as frases do WPF. URL vazia da carimbadora é o caso
    /// NORMAL (a clínica pode não ter ACT contratada); URL escrita errada é recusada aqui,
    /// senão toda assinatura falharia depois com um erro de rede que ninguém liga a esta tela.
    /// </summary>
    public static OperacaoDaClinica? LerOperacao(string? jornada, string? recall, string? carimbadora, out string? erro)
    {
        if (!TentarLerInteiro(jornada, 1, 24 * 60, out var j))
        {
            erro = "A jornada diária vai de 1 a 1440 minutos (8 h = 480).";
            return null;
        }
        if (!TentarLerInteiro(recall, 1, 3650, out var r))
        {
            erro = "Os dias de inatividade do recall vão de 1 a 3650.";
            return null;
        }
        var url = Limpar(carimbadora);
        if (url is not null && !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            erro = "O endereço da carimbadora de tempo precisa ser uma URL completa "
                   + "(ex.: https://act.exemplo.com.br/tsa). Deixe em branco se a clínica "
                   + "não tiver ACT contratada.";
            return null;
        }
        erro = null;
        return new OperacaoDaClinica(j, r, url);
    }

    /// <summary>
    /// A chave "guia no agendamento" só é tocada quando MUDOU: ligar dispara o backfill do
    /// <c>RealizadoEm</c>, e repeti-lo a cada Salvar escreveria a tabela inteira à toa.
    /// </summary>
    public static bool GravarGuiaNoAgendamento(bool naTela, bool gravada) => naTela != gravada;

    /// <summary>LIGAR a chave é o único passo da tela que depende de uma ORDEM fora dela.</summary>
    public static bool PedeConfirmacaoAoLigarGuia(bool naTela, bool gravada) => naTela && !gravada;

    public const string PerguntaLigarGuiaNoAgendamento =
        "Com a chave ligada, marcar um horário já registra o atendimento e os procedimentos dele.\n\n"
        + "Ligue SÓ DEPOIS de atualizar TODAS as máquinas da clínica: um programa antigo "
        + "confirmando presença de um horário marcado pelo novo registraria o procedimento em dobro.\n\n"
        + "Todas as máquinas já estão atualizadas?";

    // ============================ Publicação (parcela 53) ============================

    /// <summary>
    /// Há armazenamento utilizável? Vindo do ambiente já está provado; do banco, quem decide é
    /// a MESMA regra que o serviço usa (<see cref="OpcoesArmazenamento.De"/>) — perguntar de
    /// outro jeito aqui faria a tela e a publicação discordarem sobre a mesma configuração.
    /// </summary>
    public static bool TemArmazenamento(bool vemDoAmbiente, string? endpoint, string? regiao,
        string? bucket, string? chave, string? segredo)
        => vemDoAmbiente || OpcoesArmazenamento.De(endpoint, regiao, bucket, chave, segredo) is not null;

    /// <summary>
    /// Os três estados que a tela precisa distinguir — e o do meio é o perigoso: domínio
    /// cadastrado sem armazenamento faz a clínica acreditar que está publicando.
    /// </summary>
    public static string DescreverPublicacao(string? dominio, bool temArmazenamento, int dias)
    {
        if (string.IsNullOrWhiteSpace(dominio))
            return "Publicação DESLIGADA. O QR impresso na receita aponta para o validador "
                + "do ITI, e o paciente precisa levar o arquivo até a farmácia.";

        if (!temArmazenamento)
            return "Domínio cadastrado, mas SEM armazenamento configurado: os documentos "
                + "continuam sendo assinados normalmente e o link não sobe. Preencha "
                + "endpoint, balde e credenciais abaixo — ou limpe o domínio para desligar.";

        return $"Publicação LIGADA em {dominio.Trim()}. O documento assinado fica no ar "
            + $"por {dias} dias e o farmacêutico o abre escaneando o QR.";
    }

    /// <summary>
    /// O Salvar da publicação. Domínio malformado é recusado AQUI (um QR apontando para lugar
    /// nenhum dentro de um PDF já assinado não se corrige). A chave secreta segue a regra dos
    /// segredos: vazia = MANTER a gravada — EXCETO quando endpoint, balde e chave também
    /// vieram vazios, que é "deixe os quatro em branco" (desligar), e aí ela sai junto.
    /// </summary>
    public static PublicacaoDaClinica? LerPublicacao(
        string? dominio, string? dias,
        string? endpoint, string? regiao, string? bucket, string? chave,
        string? segredoDigitado, string? segredoGravado, bool vemDoAmbiente, out string? erro)
    {
        var d = Limpar(dominio);
        if (d is not null && (!Uri.TryCreate(d, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
        {
            erro = "O domínio de publicação precisa ser um endereço https completo "
                   + "(ex.: https://documentos.suaclinica.com.br). Deixe em branco para "
                   + "desligar a publicação.";
            return null;
        }

        if (!TentarLerInteiro(dias, PublicacaoDocumento.DiasPublicadoMinimo, PublicacaoDocumento.DiasPublicadoMaximo, out var n))
        {
            erro = $"Os dias no ar vão de {PublicacaoDocumento.DiasPublicadoMinimo} a "
                   + $"{PublicacaoDocumento.DiasPublicadoMaximo}.";
            return null;
        }

        if (vemDoAmbiente)
        {
            erro = null;
            return new PublicacaoDaClinica(d, n, GravarCredenciais: false, null, null, null, null, null);
        }

        var e = Limpar(endpoint);
        var b = Limpar(bucket);
        var c = Limpar(chave);
        var digitado = string.IsNullOrWhiteSpace(segredoDigitado) ? null : segredoDigitado.Trim();
        var desligando = e is null && b is null && c is null && digitado is null;
        var s = desligando ? null : digitado ?? Limpar(segredoGravado);

        var preenchidos = new[] { e, b, c, s }.Count(x => x is not null);
        if (preenchidos is > 0 and < 4)
        {
            erro = "O armazenamento precisa de endpoint, balde, chave e segredo. Preencha "
                   + "os quatro, ou deixe os quatro em branco.";
            return null;
        }

        erro = null;
        return new PublicacaoDaClinica(d, n, GravarCredenciais: true, e, Limpar(regiao), b, c, s);
    }

    public static string FrasePublicacaoSalva(bool vemDoAmbiente) => vemDoAmbiente
        ? "Publicação salva. As credenciais não foram alteradas: elas estão vindo de "
          + "variável de ambiente desta máquina."
        : "Publicação salva.";

    // ============================ Conclusão automática ============================

    public static string SituacaoConclusao(bool automatica) => automatica
        ? "Conclusão automática LIGADA. Para desligar, desmarque \"Ligar a conclusão automática\" e salve."
        : "Conclusão automática DESLIGADA: as sessões só são concluídas por quem atende. Para ligar, marque a opção, defina o prazo e salve.";

    /// <summary>
    /// Homologação 11/12/2026 (G18-A1): o botão gravava SEMPRE "ligada", com o 24 já preenchido —
    /// um clique para mexer na enfermagem ligava a conclusão automática, sem volta pela
    /// tela. Agora ligar é uma escolha explícita, pergunta antes, e desligar grava falso.
    /// </summary>
    public static bool PedeConfirmacaoAoLigarConclusao(bool ligar, bool ligadaNoBanco) => ligar && !ligadaNoBanco;

    public static string PerguntaLigarConclusao(int horas) =>
        $"A partir de agora, toda sessão salva é concluída sozinha {horas} horas depois da última gravação, e o atendimento dela é registrado automaticamente. Ligar a conclusão automática?";

    /// <summary>
    /// O prazo que vai para o banco. Ligada, ele é obrigatório e criticado; desligada, o campo não
    /// importa e o prazo gravado antes é mantido (é o que volta se alguém religar).
    /// </summary>
    public static int? PrazoParaGravar(bool ligar, string? texto, int prazoGravado, out string? erro)
    {
        if (ligar) return LerPrazoConclusao(texto, out erro);
        erro = null;
        return prazoGravado is >= 1 and <= 720 ? prazoGravado : 24;
    }

    /// <summary>O prazo em horas inteiras — a faixa é a do serviço (1 a 720), dita antes de gravar.</summary>
    /// <summary>
    /// A recusa dos dados da clínica antes de gravar (homologação dez/2026: "isto-nao-e-email" e um
    /// Registro ANS com letras eram salvos sem reclamar). Vazio continua valendo — é "não tem". O
    /// e-mail usa a MESMA definição da ficha e do lembrete (<see cref="EnderecoDeEmail"/>); o
    /// registro ANS de operadora tem 6 dígitos no padrão TISS (st_registroANS), e é o que vai no XML.
    /// </summary>
    public static string? ConferirDadosDaClinica(string? email, string? registroAns)
    {
        if (EnderecoDeEmail.Normalizar(email) is not null && !EnderecoDeEmail.Valido(email))
            return "O e-mail não parece um endereço válido (ex.: contato@clinica.com.br). Corrija ou deixe em branco.";
        if (Limpar(registroAns) is { } ans && !(ans.Length == 6 && ans.All(char.IsAsciiDigit)))
            return "O Registro ANS da operadora tem 6 dígitos, só números (é o que vai no arquivo TISS do convênio). Corrija ou deixe em branco.";
        return null;
    }

    public static int? LerPrazoConclusao(string? texto, out string? erro)
    {
        if (!TentarLerInteiro(texto, 1, 720, out var horas))
        {
            erro = "Informe o prazo em horas inteiras, de 1 a 720.";
            return null;
        }
        erro = null;
        return horas;
    }

    public static string FraseConclusaoSalva(int horas, bool ligada = true) => ligada
        ? $"Conclusão automática ligada: {horas} horas após salvar a sessão. Pendências de enfermagem continuam bloqueando a conclusão."
        : "Conclusão automática desligada. As sessões só são concluídas por quem atende.";

    public static string NomeDaModalidadeDeEnfermagem(string nome, bool ativa) => nome + (ativa ? "" : " (inativa)");

    public const string SemAcessoAoProntuario = "É necessário acesso ao prontuário para consultar as sessões pendentes.";

    public static string ResumoPendenciasConclusao(int quantas) => quantas == 0
        ? "Nenhuma sessão com prazo vencido pendente de conclusão."
        : $"{Plural.Contar(quantas, "sessão", "sessões")} com prazo vencido. Confira os impedimentos abaixo (até 100 por vez).";

    // ============================ Backup (parcelas 35 e 52) ============================

    /// <summary>Intervalo e cópias: inteiros de 1 em diante (o serviço também não aceita menos).</summary>
    public const int IntervaloBackupMaximo = 30;
    public const int CopiasBackupMaximo = 60;

    public static (int Intervalo, int Copias)? LerPoliticaBackup(string? intervalo, string? copias, out string? erro)
    {
        // G1-A6 (homologação 11/12): "copiar a cada 1000 dias" era aceito — quase 3 anos sem cópia. O teto
        // é de um mês entre cópias e de 60 cópias guardadas (com o intervalo padrão, mais de um ano).
        if (!TentarLerInteiro(intervalo, 1, IntervaloBackupMaximo, out var i))
        {
            erro = $"Copiar a cada: de 1 a {IntervaloBackupMaximo} dias. Mais que isso deixa a clínica tempo demais sem cópia.";
            return null;
        }
        if (!TentarLerInteiro(copias, 1, CopiasBackupMaximo, out var c))
        {
            erro = $"Cópias a guardar: de 1 a {CopiasBackupMaximo}.";
            return null;
        }
        erro = null;
        return (i, c);
    }

    public static string NomeDoArquivoDeBackup(DateOnly hoje) => $"backup-clinica-{hoje:yyyy-MM-dd}.json";

    public const string FiltroDoBackup = "Backup da clínica (*.json)|*.json";

    public static string ResumoDaCopiaAgora(ResultadoDaCopiaAgora r)
        => r.Falhou || r.Resumo is null
            ? $"Não foi possível copiar: {r.Erro ?? "a cópia não foi gravada."}"
            : $"Cópia gravada em {r.Caminho} — "
              + $"{Plural.Contar(r.Resumo.TotalLinhas, "registro", "registros")} em "
              + $"{Plural.Contar(r.Resumo.TotalTabelas, "tabela", "tabelas")}."
              + (r.CopiasApagadas > 0 ? $" {Plural.Contar(r.CopiasApagadas, "cópia antiga saiu", "cópias antigas saíram")} da pasta." : string.Empty);

    /// <summary>A faixa da cópia desligada. No navegador ela não manda clicar em "Copiar agora", que lá não funciona (D278).</summary>
    public static string CopiaAutomaticaDesligada(bool noNavegador)
        => "A cópia automática está DESLIGADA: nenhuma pasta de destino foi escolhida. Enquanto isso, a clínica só tem "
           + $"backup nos dias em que alguém clicar em {(noNavegador ? "Salvar cópia em…" : "Copiar agora")}.";

    /// <summary>
    /// D278: a pasta é do computador da clínica, e quem abre a tela no navegador não a alcança. A frase fica ao lado
    /// do botão desligado, com o caminho que funciona ali.
    /// </summary>
    public const string PastaSoNoAplicativo =
        "A pasta só é escolhida no aplicativo do computador da clínica, nesta mesma tela: é ele que grava a cópia automática. "
        + "Pelo navegador, use \"Salvar cópia em…\" e guarde o arquivo baixado fora deste computador.";

    public static string ResumoDoArquivoGerado(ResumoDoBackup m, string caminho)
        => $"{Plural.Contar(m.TotalLinhas, "registro", "registros")} de {Plural.Contar(m.TotalTabelas, "tabela", "tabelas")} {Plural.Palavra(m.TotalLinhas, "gravado", "gravados")} em {DestinoDeArquivo.NaTela(caminho)}.";

    /// <summary>Backup vazio é tecnicamente válido e praticamente inútil: a diferença é ESCRITA.</summary>
    public static string ResumoDaConferencia(ResumoDoBackup m) => m.Vazio
        ? $"ATENÇÃO: o arquivo abriu, tem {Plural.Contar(m.TotalTabelas, "tabela", "tabelas")} e NENHUM registro. "
          + "Ele não serve para restaurar a clínica."
        : $"Backup de {m.GeradoEm.ToString("dd/MM/yyyy HH:mm", PtBr)} — {Plural.Contar(m.TotalLinhas, "registro", "registros")} "
          + $"em {Plural.Contar(m.TotalTabelas, "tabela", "tabelas")}. "
          + $"Pacientes: {m.Pacientes.ToString("N0", PtBr)} · "
          + $"Evoluções: {m.Evolucoes.ToString("N0", PtBr)} · "
          + $"Lançamentos: {m.Lancamentos.ToString("N0", PtBr)}.";

    public const string PastaInacessivel =
        "A pasta escolhida não existe ou não está acessível desta máquina agora. Escolha uma "
        + "pasta de rede ou de nuvem sincronizada que esteja ligada.";

    /// <summary>
    /// A tela NÃO restaura — restaurar é ato de implantação ou de desastre, e a proteção certa
    /// contra o clique errado não é uma caixa de confirmação: é não haver botão.
    /// </summary>
    public const string SobreRestauracao =
        "Para RESTAURAR um backup, fale com o suporte. A restauração substitui a base inteira, só entra numa base "
        + "vazia e é feita junto com quem acompanha a operação — por isso ela não tem botão aqui.";

    // ============================ Campos personalizados (set/2026) ============================

    public static string OndeApareceOCampo(string? modalidadeCodigo) => string.IsNullOrWhiteSpace(modalidadeCodigo)
        ? "todas as modalidades"
        : CatalogoModalidades.Nome(modalidadeCodigo);

    /// <summary>
    /// O tipo do campo com acento: o humanizador do <c>RotulosEnum</c> devolvia "Numero" e
    /// "Sim nao" na tela WPF (o enum não tem rótulo declarado).
    /// </summary>
    public static string RotuloDoTipoDeCampo(Clinica.Domain.Entities.TipoCampoPersonalizado tipo) => tipo switch
    {
        Clinica.Domain.Entities.TipoCampoPersonalizado.Texto => "Texto",
        Clinica.Domain.Entities.TipoCampoPersonalizado.TextoLongo => "Texto longo",
        Clinica.Domain.Entities.TipoCampoPersonalizado.Numero => "Número",
        Clinica.Domain.Entities.TipoCampoPersonalizado.SimNao => "Sim / Não",
        Clinica.Domain.Entities.TipoCampoPersonalizado.Data => "Data",
        Clinica.Domain.Entities.TipoCampoPersonalizado.Lista => "Lista",
        _ => RotulosEnum.De(tipo)
    };

    public static string SituacaoDoCampo(bool ativo) => ativo ? "Ativo" : "Desativado";

    public static string LimiteDeCampos =>
        $"Até {CampoPersonalizadoService.MaximoAtivos} campos ativos — uma folha com campos "
        + "demais deixa de ser preenchida, e o que se perde não é o campo novo, são os do sistema.";

    public static string PerguntaDesativarCampo(string rotulo)
        => $"“{rotulo}” deixa de aparecer na folha da sessão.\n\n"
           + "O que já foi registrado nele CONTINUA no prontuário — desativar não apaga nada.";

    // ============================ Termos do procedimento (parcela 66) ============================

    public static string ResumoDasDeclaracoes(int quantas) => quantas switch
    {
        0 => "sem declarações",
        1 => "1 declaração",
        var n => $"{n} declarações"
    };

    public static string SituacaoDaExigencia(bool ativa, bool soValeNoDia) => (ativa, soValeNoDia) switch
    {
        (false, _) => "Desligado",
        (true, true) => "Exigido a cada sessão",
        _ => "Exigido — vale a partir da assinatura"
    };

    public static string AcaoDaExigencia(bool ativa) => ativa ? "Desligar" : "Ligar";

    /// <summary>Antes de gravar o termo: nome e texto, com as frases do WPF. Null = pode gravar.</summary>
    public static string? ConferirTermo(string? nome, string? corpo)
    {
        if (string.IsNullOrWhiteSpace(nome)) return "Dê um nome ao termo (ex.: \"Termo do BSV\").";
        if (string.IsNullOrWhiteSpace(corpo)) return "Escreva o texto do termo — é o que o paciente vai ler e assinar.";
        return null;
    }

    public const string PerguntaCriarTermosDoBsv =
        "Serão criados os dois termos do BSV com o texto aprovado pela clínica:\n\n"
        + "• TCLE — o paciente assina UMA vez, e ele fica registrado na ficha;\n"
        + "• Termo da sessão — o paciente assina a CADA sessão.\n\n"
        + "As duas modalidades de BSV passam a exigi-los. Confirma?";

    /// <summary>A substituição lista o que está amarrado HOJE — só as exigências ativas.</summary>
    public static string PerguntaSubstituirTermosDoBsv(IEnumerable<string?> termosEmUso)
    {
        var emUso = string.Join("; ", termosEmUso.Select(t => $"\"{t ?? "termo"}\"").Distinct());
        return $"O BSV já exige termo: {emUso}.\n\n"
               + "Essas exigências serão DESLIGADAS e as modalidades de BSV "
               + "passam a exigir os dois termos novos. Os termos já assinados "
               + "não mudam — cada um guarda o texto que o paciente leu.\n\n"
               + "Substituir?";
    }

    public const string FraseTermosDoBsvCriados =
        "Termos do BSV amarrados às duas modalidades: o TCLE é assinado uma "
        + "vez e fica na ficha; o Termo da sessão é assinado a cada sessão.";

    public static string PerguntaDesligarExigencia(string termo, string modalidade)
        => $"O balcão deixa de cobrar o termo \"{termo}\" em {modalidade}. "
           + "Os termos já assinados continuam guardados. Confirma?";
}

/// <summary>O bloco "Operação" já validado.</summary>
public sealed record OperacaoDaClinica(int JornadaMinutos, int DiasInatividadeRecall, string? CarimbadoraDeTempo);

/// <summary>
/// O que os formulários abertos pelas Configurações (Termos do procedimento, Campos do prontuário, O que a clínica atende
/// por convênio) têm de NÃO GRAVADO. Eles gravam sem fechar (cada termo, cada campo, cada convênio tem o próprio Salvar),
/// e a marca genérica do formulário — "algo foi digitado desde que abriu" — seguia acesa depois do Salvar e até ao só
/// trocar o convênio ou o procedimento na lista: o × e o Esc perguntavam "Descartar o que foi digitado?" sem nada a
/// perder (homologação de 21/12/2026). Aqui a conta é a de verdade: o que está na tela × o que está gravado.
/// </summary>
public static class AlteracoesDosFormulariosDaClinica
{
    /// <summary>
    /// O termo em foco difere do gravado (ou, termo novo, tem algo escrito); a declaração digitada e ainda não
    /// acrescentada também conta. Escolher o procedimento da amarração não conta: é escolha, não texto.
    /// </summary>
    public static bool TermoAlterado(string? nome, string? titulo, string? corpo, IEnumerable<string> declaracoes,
        string? declaracaoNova, ModeloDocumento? gravado)
    {
        if (!string.IsNullOrWhiteSpace(declaracaoNova)) return true;
        var linhas = declaracoes.ToList();
        if (gravado is null)
            return !string.IsNullOrWhiteSpace(nome) || !string.IsNullOrWhiteSpace(titulo) || !string.IsNullOrWhiteSpace(corpo)
                   || linhas.Any(d => !string.IsNullOrWhiteSpace(d));
        return !Igual(nome, gravado.Nome) || !Igual(titulo, gravado.Titulo) || !Igual(corpo, gravado.Corpo)
               || !linhas.SequenceEqual(gravado.Itens.OrderBy(i => i.Ordem).Select(i => i.Descricao));
    }

    /// <summary>O campo em edição difere do gravado (ou, campo novo, saiu do que o "Novo campo" deixa).</summary>
    public static bool CampoAlterado(string? rotulo, TipoCampoPersonalizado tipo, string? opcoes, string? ajuda,
        string? modalidade, bool ativo, CampoPersonalizadoProntuario? gravado)
    {
        gravado ??= new CampoPersonalizadoProntuario { Rotulo = string.Empty, Tipo = TipoCampoPersonalizado.Texto, Ativo = true };
        return !Igual(rotulo, gravado.Rotulo) || tipo != gravado.Tipo || !Igual(opcoes, gravado.Opcoes) || !Igual(ajuda, gravado.Ajuda)
               || !Igual(modalidade, gravado.ModalidadeCodigo) || ativo != gravado.Ativo;
    }

    /// <summary>O que está marcado para o convênio difere do gravado (sem cobertura gravada = nada restringe).</summary>
    public static bool CoberturaAlterada(IEnumerable<string> naoAtendidas, IEnumerable<string> especialidades, string? intervalo,
        CoberturaDoConvenio? gravada)
    {
        gravada ??= new CoberturaDoConvenio([], [], 0);
        var dias = int.TryParse(intervalo?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var d) ? d : (int?)null;
        return !MesmoConjunto(naoAtendidas, gravada.ModalidadesNaoAtendidas)
               || !MesmoConjunto(especialidades, gravada.Especialidades)
               || dias != gravada.IntervaloDias;
    }

    private static bool Igual(string? a, string? b) => string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);

    private static bool MesmoConjunto(IEnumerable<string> a, IEnumerable<string> b)
        => new HashSet<string>(a, StringComparer.OrdinalIgnoreCase).SetEquals(b);
}

/// <summary>O bloco "Publicação" já validado. Sem <see cref="GravarCredenciais"/>, as credenciais vêm do ambiente e não se tocam.</summary>
public sealed record PublicacaoDaClinica(
    string? Dominio, int Dias, bool GravarCredenciais,
    string? Endpoint, string? Regiao, string? Bucket, string? Chave, string? Segredo);

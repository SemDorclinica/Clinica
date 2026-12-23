using Clinica.Domain.Entities;

namespace Clinica.Application.Servicos;

public sealed record RegistroInfusaoExterna(int PacienteId, int MedicoId, int? AgendamentoId,
    DateOnly Data, TimeOnly Hora, string Texto, string Orientacao,
    string? Volume = null, string? Diluente = "SF 0,9%", string? Tempo = "1h",
    ViaAdministracao Via = ViaAdministracao.Endovenosa, bool ConfirmouAlergia = false,
    DateOnly? DataPrescricao = null, TimeOnly? HoraPrescricao = null,
    int? RetificaPrescricaoId = null);

public sealed partial class PrescricaoInternaService
{
    /// <summary>Devolve a avaliação ao executante, mantendo imutável a folha já assinada.</summary>
    public async Task DevolverInfusaoExternaAsync(int prescricaoId, int usuarioId, string motivo,
        CancellationToken ct = default)
    {
        var p = await Exigir(prescricaoId, ct);
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct);
        if (usuario is null || !usuario.Ativo || !usuario.Pode(Permissao.Prescrever)
            || usuario.ProfissionalId != p.ProfissionalId)
            throw new UnauthorizedAccessException("Somente o médico responsável pode devolver esta infusão.");
        if (!p.AguardaValidacaoMedica || (!p.ModoSemAssinatura && p.AssinaturaDaExecucao?.ArquivoId is null))
            throw new InvalidOperationException("A devolução exige a execução assinada e uma pendência médica aberta.");
        if (motivo?.Trim().Length is not (>= 5 and <= 500))
            throw new InvalidOperationException("Descreva o motivo da devolução (5 a 500 caracteres).");
        p.DevolvidaEm = DateTime.Now;
        p.DevolvidaPorUsuarioId = usuarioId;
        p.MotivoDevolucao = motivo.Trim();
        p.AtualizadoEm = p.DevolvidaEm;
        p.AtualizadoPor = usuario.Login;
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria { PacienteId = p.PacienteId,
            Operador = usuario.Login, Acao = "InfusaoExternaDevolvida",
            Detalhe = $"{p.Numero}: devolvida à enfermagem. Motivo: {p.MotivoDevolucao}"
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    /// <summary>Corrige horários de um registro externo antes da primeira assinatura, mantendo auditoria.</summary>
    public async Task CorrigirHorariosInfusaoExternaAsync(int prescricaoId, int usuarioId,
        DateOnly dataPrescricao, TimeOnly horaPrescricao, DateOnly dataExecucao, TimeOnly horaExecucao,
        string motivo, CancellationToken ct = default)
    {
        var p = await Exigir(prescricaoId, ct);
        if (!p.OrigemEnfermagem || p.RegistradaPorUsuarioId != usuarioId || p.Cancelada
            || p.AssinadaEm is not null || p.LiberadaSemAssinaturaEm is not null || p.Assinaturas.Count > 0)
            throw Tablet.ErroFormularioTablet.Criar("Os horários só podem ser corrigidos pela enfermagem antes da primeira assinatura.");
        if (motivo?.Trim().Length is not (>= 5 and <= 500))
            throw Tablet.ErroFormularioTablet.Criar("Informe o motivo da correção (5 a 500 caracteres).");
        var agora = DateTime.Now;
        // R5-A5 (homologação 11/12/2026): a MESMA regra e as MESMAS frases da criação.
        var paciente = await _repo.ObterPacienteAsync(p.PacienteId, ct);
        ExigirHorariosDaInfusao(dataPrescricao, horaPrescricao, dataExecucao, horaExecucao,
            paciente?.DataNascimento, agora);
        var checagem = p.Itens.Single().ChecagemVigente
            ?? throw Tablet.ErroFormularioTablet.Criar("Não há execução para corrigir.");
        var anterior = $"prescrição {p.Data:dd/MM/yyyy} {p.Hora:HH\\:mm}; execução "
            + $"{(checagem.DataRealizacao ?? DateOnly.FromDateTime(checagem.RegistradoEm)):dd/MM/yyyy} {checagem.HoraRealizacao:HH\\:mm}";
        p.Data = dataPrescricao; p.Hora = horaPrescricao;
        checagem.DataRealizacao = dataExecucao; checagem.HoraRealizacao = horaExecucao;
        p.AtualizadoEm = agora;
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct);
        p.AtualizadoPor = usuario?.Login;
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria { PacienteId = p.PacienteId,
            Operador = usuario?.Login ?? "?", Acao = "InfusaoExternaHorariosCorrigidos",
            Detalhe = $"{p.Numero}: {anterior} → prescrição {dataPrescricao:dd/MM/yyyy} {horaPrescricao:HH\\:mm}; execução {dataExecucao:dd/MM/yyyy} {horaExecucao:HH\\:mm}. Motivo: {motivo.Trim()}"
        }, ct);
        await _repo.SalvarAsync(ct);
    }

    public async Task<IReadOnlyList<Profissional>> MedicosParaValidacaoAsync(CancellationToken ct = default)
        => (await _repo.UsuariosAsync(ct))
            .Where(u => u.Ativo && u.Profissional?.Ativo == true
                && u.Perfil is PerfilAcesso.Profissional or PerfilAcesso.Gerente
                && u.Pode(Permissao.Prescrever))
            .Select(u => u.Profissional!).DistinctBy(p => p.Id).OrderBy(p => p.Nome).ToList();

    /// <summary>Documenta execução já realizada. Não cria uma prescrição médica assinada nem conclui a sessão.</summary>
    public async Task<PrescricaoInterna> RegistrarExecucaoExternaAsync(RegistroInfusaoExterna dados,
        int usuarioId, CancellationToken ct = default)
    {
        var usuario = await _repo.ObterUsuarioAsync(usuarioId, ct);
        if (usuario is null || !usuario.Ativo || usuario.Profissional?.Ativo != true
            || !usuario.Pode(Permissao.ChecarPrescricao | Permissao.RegistrarEvolucaoEnfermagem))
            throw new UnauthorizedAccessException("Seu acesso não permite registrar execução de enfermagem.");
        var autor = new IdentificacaoExecutante(usuario.Id, usuario.Profissional.Nome, usuario.Profissional.RegistroConselho);
        autor.Exigir("registrar a infusão realizada");
        var medico = (await MedicosParaValidacaoAsync(ct)).FirstOrDefault(p => p.Id == dados.MedicoId);
        if (medico?.Ativo != true || medico.Id == usuario.ProfissionalId)
            throw Tablet.ErroFormularioTablet.Criar("Escolha o médico responsável pela orientação, diferente do executante.");
        var paciente = await _repo.ObterPacienteAsync(dados.PacienteId, ct)
            ?? throw new InvalidOperationException("Paciente não encontrado.");
        PrescricaoInterna? anterior = null;
        if (dados.RetificaPrescricaoId is { } anteriorId)
        {
            anterior = await Exigir(anteriorId, ct);
            if (!anterior.OrigemEnfermagem || anterior.DevolvidaEm is null
                || anterior.Retificacao is not null || anterior.PacienteId != dados.PacienteId
                || anterior.ProfissionalId != dados.MedicoId || anterior.RegistradaPorUsuarioId != usuarioId)
                throw Tablet.ErroFormularioTablet.Criar("A correção deve partir de uma infusão devolvida a este executante e ainda sem nova versão.");
        }
        if (string.IsNullOrWhiteSpace(dados.Texto) || dados.Texto.Length > 20000
            || string.IsNullOrWhiteSpace(dados.Orientacao) || dados.Orientacao.Length > 2000)
            throw Tablet.ErroFormularioTablet.Criar("Descreva a infusão realizada e a orientação médica recebida fora do sistema.");
        if (dados.Volume?.Length > 60 || dados.Diluente?.Length > 120 || dados.Tempo?.Length > 60 || !Enum.IsDefined(dados.Via))
            throw Tablet.ErroFormularioTablet.Criar("Confira volume, diluente, tempo e via de administração.");
        // R5-A4 (homologação 11/12/2026): "abc", "-5", "99999" e "999 horas" eram gravados. O volume
        // aqui é o da infusão inteira — o mesmo critério do volume total do posto da médica.
        if (!VolumeTotalValido(dados.Volume))
            throw Tablet.ErroFormularioTablet.Criar(Maiuscula(FraseVolume));
        if (!TempoDeInfusaoValido(dados.Tempo))
            throw Tablet.ErroFormularioTablet.Criar(Maiuscula(FraseTempo));
        if (dados.DataPrescricao.HasValue != dados.HoraPrescricao.HasValue)
            throw Tablet.ErroFormularioTablet.Criar("Informe data e hora da prescrição juntas.");
        ExigirHorariosDaInfusao(dados.DataPrescricao ?? dados.Data, dados.HoraPrescricao ?? dados.Hora,
            dados.Data, dados.Hora, paciente.DataNascimento, DateTime.Now);
        if (dados.AgendamentoId is { } id)
        {
            var sessao = await _repo.ObterAgendamentoAsync(id, ct);
            if (sessao is null || sessao.PacienteId != dados.PacienteId || sessao.ProfissionalId != dados.MedicoId
                || sessao.Status is not (StatusAgendamento.Agendado or StatusAgendamento.Realizado))
                throw Tablet.ErroFormularioTablet.Criar("A sessão deve pertencer ao paciente e ao médico responsável informados.");
        }
        var conferencia = await _conferencia.ConferirAsync(dados.PacienteId, [dados.Texto], ct);
        if (conferencia.ExigeConfirmacao && !dados.ConfirmouAlergia)
            throw Tablet.ErroFormularioTablet.Criar("Há alerta de alergia. Confira o prontuário e registre a revisão antes de continuar.");
        var semAssinatura = await ContinuidadeSemAssinatura.HabilitadaAsync(_repo, ct);
        var agora = DateTime.Now;
        var numero = await _repo.ProximoNumeroPrescricaoInternaAsync(agora.Year, ct);
        var p = new PrescricaoInterna {
            Numero = $"PRE {agora.Year}/{numero:0000}", CodigoVerificacao = GerarCodigo(),
            PacienteId = dados.PacienteId, ProfissionalId = dados.MedicoId, AgendamentoId = dados.AgendamentoId,
            Data = dados.DataPrescricao ?? dados.Data, Hora = dados.HoraPrescricao ?? dados.Hora, OrigemEnfermagem = true,
            OrientacaoExterna = dados.Orientacao.Trim(), RegistradaPorUsuarioId = usuario.Id,
            RetificaPrescricaoId = anterior?.Id,
            Situacao = SituacaoPrescricao.Encerrada, ExigeAssinaturaEletronicaDaExecucao = !semAssinatura, ModoSemAssinatura = semAssinatura,
            CriadoPor = usuario.Login, CriadoEm = agora, EncerradaEm = agora,
            Itens = [new() { Ordem = 1, Descricao = dados.Texto.Trim(), Volume = Limpar(dados.Volume),
                Diluente = Limpar(dados.Diluente), TempoInfusao = Limpar(dados.Tempo), Via = dados.Via,
                Checagens = [new() { Situacao = SituacaoChecagem.Realizado, DataRealizacao = dados.Data, HoraRealizacao = dados.Hora,
                    ExecutanteCpf = usuario.Profissional?.Cpf, ExecutanteUsuarioId = usuario.Id, ExecutanteNome = autor.Nome, ExecutanteConselho = autor.Conselho,
                    RegistradoEm = agora }] }]
        };
        await _repo.AdicionarPrescricaoInternaAsync(p, ct);
        if (anterior is not null) anterior.Retificacao = p;
        await _repo.RegistrarAuditoriaAsync(new EventoAuditoria { PacienteId = p.PacienteId,
            Operador = usuario.Login, Acao = "InfusaoExternaRegistrada",
            Detalhe = $"{p.Numero}: execução registrada; responsável {dados.MedicoId}; " + (semAssinatura ? "salva sem assinatura digital; aguarda avaliação médica." : "aguarda assinaturas.")
                + (anterior is null ? "" : $" Retifica a folha devolvida {anterior.Numero}.")
                + " A sessão e o registro do atendimento não foram alterados."
        }, ct);
        await _repo.SalvarAsync(ct);
        return p;
    }

    /// <summary>
    /// Data e hora de uma prescrição de infusão: a MESMA regra no posto da médica (rascunho e
    /// "Corrigir rascunho"), no registro externo da enfermagem e na correção de horários
    /// (homologação 11/12/2026, R1-A6, R1-A8g, R5-A4, R5-A5). Nunca antes do nascimento, nunca
    /// no futuro (5 min de folga para o relógio), e a frase diz qual campo corrigir.
    /// </summary>
    public static void ExigirMomentoDaInfusao(DateOnly data, TimeOnly hora, string oQue,
        DateOnly? nascimento, DateTime agora)
    {
        Clinica.Domain.Regras.DatasDigitadas.ExigirClinica(data, $"a data da {oQue}",
            DateOnly.FromDateTime(agora), nascimento);
        if (data.ToDateTime(hora) > agora.AddMinutes(5))
            throw new Clinica.Domain.Regras.DataDigitadaInvalidaException(
                $"A hora da {oQue} ({hora:HH\\:mm} de {data:dd/MM/yyyy}) não pode ser no futuro.");
    }

    /// <summary>
    /// Prescrição e execução da infusão externa: as duas datas válidas e a execução não
    /// antes da prescrição. Usada pela criação E pela correção de horários.
    /// </summary>
    public static void ExigirHorariosDaInfusao(DateOnly dataPrescricao, TimeOnly horaPrescricao,
        DateOnly dataExecucao, TimeOnly horaExecucao, DateOnly? nascimento, DateTime agora)
    {
        ExigirMomentoDaInfusao(dataPrescricao, horaPrescricao, "prescrição", nascimento, agora);
        ExigirMomentoDaInfusao(dataExecucao, horaExecucao, "execução", nascimento, agora);
        if (dataExecucao.ToDateTime(horaExecucao) < dataPrescricao.ToDateTime(horaPrescricao))
            throw new Clinica.Domain.Regras.DataDigitadaInvalidaException(
                $"A execução ({dataExecucao:dd/MM/yyyy} {horaExecucao:HH\\:mm}) é antes da prescrição "
                + $"({dataPrescricao:dd/MM/yyyy} {horaPrescricao:HH\\:mm}): confira as datas e as horas.");
    }

    private static string Maiuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Clinica.Application.Modelos;
using Clinica.Application.Servicos;
using Clinica.Domain;
using Clinica.Domain.Entities;
using Clinica.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

// Ferramenta administrativa de uso único. Nunca é executada pelo serviço web.
//
// Dez/2026 (proposta de CI/homologação, passo 5): a homologação nasce SÓ com dados fictícios. A versão
// anterior copiava da produção os usuários e profissionais reais — nome, CPF, registro no conselho e o
// HASH DA SENHA —, e a homologação ficava com a mesma senha da produção. Agora a ferramenta não abre
// banco nenhum além do novo: não há "origem".
//
//   PrepararHomologacao semear    clinica_posto_hml_AAAAMMDD   (com CLINICA_HML_SENHA no ambiente)
//   PrepararHomologacao verificar clinica_posto_hml_AAAAMMDD
//   PrepararHomologacao migrar    clinica_posto_hml_AAAAMMDD   (o ensaio da migration, a cada deploy de hml)
//   PrepararHomologacao completar clinica_posto_hml_AAAAMMDD   (com CLINICA_HML_SENHA: acrescenta a um banco JÁ
//                                 semeado o usuário fictício de equipe que faltar — nunca mexe nos que existem)
//
// A senha dos usuários de teste vem da variável CLINICA_HML_SENHA (quem roda o instalar.py a informa;
// ela não fica no repositório nem no banco em claro). É a mesma que vai, com o login, na credencial do
// aceite (verificar-continuidade-hml.py) e no secret CLINICA_HML_CONTAS do GitHub.
//
// Dez/2026 — A EXCEÇÃO: os dois modos da produção, chamados só pelo clinica-deploy migrar-producao, com o pacote
// que a homologação aceitou (docs/deploy-automatico.md). Mexem no ESQUEMA pelas migrations da suíte; nenhum dado
// é copiado de um banco para o outro.
//
//   PrepararHomologacao pendentes-producao clinica   (só lê: quantas migrations faltam)
//   PrepararHomologacao migrar-producao    clinica   (aplica as que faltam, todas ou nenhuma)
var producao=args.Length==2 && args[0] is ("pendentes-producao" or "migrar-producao");
if(args.Length!=2 || (producao ? args[1]!="clinica" : !Regex.IsMatch(args[1],"^clinica_posto_hml_[0-9]{8}$") || args[0] is not ("semear" or "verificar" or "migrar" or "completar")))
    throw new InvalidOperationException("Uso: PrepararHomologacao semear|verificar|migrar|completar clinica_posto_hml_AAAAMMDD | pendentes-producao|migrar-producao clinica");
if(args[0]=="verificar") {await Verificar.Rodar(args[1]);return;}
// O ENSAIO DA MIGRATION (dez/2026, passo 6/8): as migrations da main aplicadas PRIMEIRO no banco de homologação.
if(args[0]=="migrar") {await Migrar.Homologacao(args[1]);return;}
if(args[0]=="pendentes-producao") {await Migrar.PendentesProducao(args[1]);return;}
if(args[0]=="migrar-producao") {await Migrar.Producao(args[1]);return;}

var senha=Environment.GetEnvironmentVariable("CLINICA_HML_SENHA");
if(HashSenha.Criticar(senha) is { } critica)
    throw new InvalidOperationException("CLINICA_HML_SENHA: "+critica);

await using var destino=new ClinicaDbContext(new DbContextOptionsBuilder<ClinicaDbContext>().UseNpgsql(
    new NpgsqlConnectionStringBuilder {Host="/var/run/postgresql",Port=45432,Database=args[1],Username="postgres",IncludeErrorDetail=false}.ConnectionString).Options);

UsuarioSistema Usuario(string nome,string login,PerfilAcesso perfil,int? profissionalId)
{
    var (hash,sal)=HashSenha.Gerar(senha!);
    return new UsuarioSistema {Nome=nome,Login=UsuarioSistema.NormalizarLogin(login),SenhaHash=hash,SenhaSalt=sal,
        Perfil=perfil,ProfissionalId=profissionalId,Ativo=true,DeveTrocarSenha=false,CriadoEm=DateTime.Now};
}
// A equipe fictícia SEM profissional: a recepção (a gestão web na área Recepção, o posto e a coleta) e o
// gerente (a gestão web inteira — docs/gestao-web.md). A médica, que precisa do profissional, nasce só na semente.
var equipeSemProfissional=new (string Nome,string Login,PerfilAcesso Perfil)[]
{
    ("Recepção Teste Homologação (fictícia)","hml.recepcao",PerfilAcesso.Recepcao),
    ("Gerente Teste Homologação (fictícia)","hml.gerente",PerfilAcesso.Gerente),
};

if(args[0]=="completar")
{
    // Banco já semeado (o paciente fictício existe) e só usuário de teste: nada do que existe é alterado.
    if(!await destino.Pacientes.AnyAsync(p=>p.Nome.StartsWith("HOMOLOGAÇÃO — paciente fictício")))
        throw new InvalidOperationException("Banco sem a semente fictícia: rode 'semear' primeiro.");
    var existentes=await destino.Usuarios.Select(u=>u.Login).ToListAsync();
    var novos=equipeSemProfissional.Where(e=>!existentes.Contains(UsuarioSistema.NormalizarLogin(e.Login)))
        .Select(e=>Usuario(e.Nome,e.Login,e.Perfil,null)).ToList();
    destino.Usuarios.AddRange(novos);
    await destino.SaveChangesAsync();
    Console.WriteLine($"HOMOLOGACAO_COMPLETADA; usuarios_novos={novos.Count}; logins={string.Join(',',novos.Select(u=>u.Login))}");
    return;
}

await destino.Database.MigrateAsync();
// A migration PedidoDoPacientePeloWhatsApp semeia o usuário técnico (semdor.sistema): ele não é dado de ninguém.
if(await destino.Usuarios.AnyAsync(u=>u.Login!=UsuarioTecnico.Login)||await destino.Pacientes.AnyAsync()||await destino.Profissionais.AnyAsync())
    throw new InvalidOperationException("Homologação já contém dados; não sobrescrever.");

await using var tx=await destino.Database.BeginTransactionAsync();

// A equipe fictícia: uma médica (atende no posto e no tablet), uma recepcionista e um gerente (a gestão web).
// Nenhum CPF, conselho ou nome de verdade; o "HML" no nome deixa claro em qualquer tela ou PDF.
var medica=new Profissional {Nome="Dra. Teste Homologação (fictícia)",NomeCurto="Dra. Teste HML",
    RegistroConselho="CRM-XX 000000 (fictício)",ConselhoProfissional="06",NumeroConselho="000000",UfConselho="33",Ativo=true};
destino.Profissionais.Add(medica);
await destino.SaveChangesAsync();

var usuarios=new[] {Usuario("Dra. Teste Homologação (fictícia)","hml.medica",PerfilAcesso.Profissional,medica.Id)}
    .Concat(equipeSemProfissional.Select(e=>Usuario(e.Nome,e.Login,e.Perfil,null))).ToArray();
destino.Usuarios.AddRange(usuarios);

// O prestador fictício: código e CNPJ zerados. O envio TISS não tem credencial nenhuma neste banco
// (Configuracoes "TissLogin:"/"TissSenha:" ausentes), então não há como chamar operadora daqui.
var prestador=new DadosPrestador {CodigoNaOperadora="000000",Cnpj="00000000000000",
    RazaoSocial="CLÍNICA FICTÍCIA DE HOMOLOGAÇÃO",NomeFantasia="Homologação SemDor (fictícia)",
    Endereco="Endereço fictício de homologação",Telefone="(00) 0000-0000"};
destino.Configuracoes.Add(new ConfiguracaoGlobal {Chave=ParametrosService.ChavePrestador,
    Valor=JsonSerializer.Serialize(prestador,new JsonSerializerOptions {Converters={new System.Text.Json.Serialization.JsonStringEnumConverter()}})});

var tcle=ModelosTermoBsv.Consentimento();tcle.Id=1;var bsv=ModelosTermoBsv.TermoDaSessao();bsv.Id=2;
destino.ModelosDocumento.AddRange(tcle,bsv);

// O paciente fictício que o aceite (verificar-continuidade-hml.py) procura pelo marcador do nome.
var hoje=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"America/Sao_Paulo").DateTime);
var paciente=new Paciente {Nome=$"HOMOLOGAÇÃO — paciente fictício {medica.Id}",DataNascimento=new(1980,1,15),
    Documento="00000000000",Endereco="Endereço fictício para homologação",Convenio=Convenio.UnimedPadrao,
    Observacoes="DADOS FICTÍCIOS. NÃO USAR PARA ASSISTÊNCIA."};
destino.Pacientes.Add(paciente);
destino.Agendamentos.Add(new Agendamento {Paciente=paciente,ProfissionalId=medica.Id,
    DataHora=hoje.ToDateTime(new(9,0)),ModalidadePrevista=ModalidadeAtendimento.AcupunturaSimples});
destino.Evolucoes.Add(new Evolucao {Paciente=paciente,ProfissionalId=medica.Id,Data=hoje.AddDays(-7),
    TextoEvolucao="Registro fictício para testar a cópia e revisão pelo profissional.",CriadoPor="homologação"});

await destino.SaveChangesAsync();
await destino.Database.ExecuteSqlRawAsync("SELECT setval(pg_get_serial_sequence('\"ModelosDocumento\"','Id'), COALESCE((SELECT MAX(\"Id\") FROM \"ModelosDocumento\"),1),true)");
await tx.CommitAsync();
Console.WriteLine($"HOMOLOGACAO_PREPARADA; usuarios_ficticios={usuarios.Length}; logins={string.Join(',',usuarios.Select(u=>u.Login))}; dados_reais_copiados=0");

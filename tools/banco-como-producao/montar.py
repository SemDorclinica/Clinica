"""Monta, num Postgres DESCARTÁVEL do runner, um banco com a topologia de privilégios da produção.

Produção (docs/agentes/regras-de-negocio.md, tópico SolicitacoesEnfermagem): os apps entram como
`clinica`, DONO do banco e das tabelas que as migrations deles criam; as tabelas do POSTO nascem
pelos scripts do atualizador (deploy/tablet/atualizar-posto.py) rodados como `postgres`, e o
`clinica` só recebe SELECT/INSERT/UPDATE nelas. Migration nova com CREATE TRIGGER ou FOREIGN KEY
para uma tabela do posto falha com 42501 e o app NÃO ABRE. A suíte aplica as migrations como
superusuário e não vê isso; este banco vê.

O que é COPIADO da fonte da produção (nada reescrito à mão):
  * o mapa migration → script do posto: o dicionário `arquivos_migracao` do atualizar-posto.py;
  * os scripts: deploy/tablet/migracao-*.sql, como `postgres`, com o mesmo SET e a mesma recusa de
    DROP/TRUNCATE/DELETE do atualizador. Script do mapa que não existe mais no repositório
    (migracao-enfermagem.sql) é gerado pelo `dotnet ef migrations script --idempotent` das mesmas
    migrations — é o mesmo formato dos que existem (o resumo diz quais foram gerados);
  * os GRANTs: o TRECHO do atualizar-posto.py que monta a lista `conceder` (de `conceder=[]` até a
    gravação de permissoes-aplicar.sql), executado aqui com um `sql()` que fala com o banco local,
    uma vez por migration do mapa e uma sem migration — como cada publicação fez;
  * o papel da ponte do CRM: deploy/ponte-crm/papel-ponte-crm.sql pelas mesmas funções do deploy.

O banco nasce na última migration da `main` (a base de produção); as migrations NOVAS do PR ficam
pendentes de propósito: quem as aplica é o próprio .exe, como `clinica`, ao abrir (abrir-apps.ps1).

Uso (Windows do CI): python tools/banco-como-producao/montar.py <saida>
Ambiente: PGBIN (psql do runner), PGPASSWORD (do postgres do runner), CLINICA_SENHA (gerada por
execução), BANCO_BASE_REF (padrão origin/main).
"""
import ast, json, os, pathlib, re, subprocess, sys

RAIZ = pathlib.Path(__file__).resolve().parents[2]
ATUALIZADOR = RAIZ / 'deploy' / 'tablet' / 'atualizar-posto.py'
MIGRATIONS = RAIZ / 'src' / 'Clinica.Infrastructure' / 'Migrations'
BANCO, DONO, PORTAL = 'clinica', 'clinica', 'clinica-tablet'  # os nomes da produção
PSQL = str(pathlib.Path(os.environ.get('PGBIN', '')) / ('psql.exe' if os.name == 'nt' else 'psql'))
SAIDA = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else 'artifacts/banco-como-producao').resolve()
SAIDA.mkdir(parents=True, exist_ok=True)
resumo = {'passos': [], 'gerados': [], 'concessoes': 0}


def psql(query, usuario='postgres', banco=BANCO):
    env = dict(os.environ, PGCLIENTENCODING='UTF8')
    if usuario == DONO:
        env['PGPASSWORD'] = os.environ['CLINICA_SENHA']
    r = subprocess.run([PSQL, '-h', '127.0.0.1', '-p', '5432', '-U', usuario, '-d', banco, '-XAt', '-v', 'ON_ERROR_STOP=1'],
                       input=query.encode('utf-8'), capture_output=True, env=env)
    if r.returncode != 0:
        raise RuntimeError(f'psql ({usuario}) falhou: {r.stderr.decode("utf-8", "replace")}')
    return r.stdout.decode('utf-8').strip()


def sql(query):  # a assinatura do atualizador: como postgres, no banco da clínica
    return psql(query)


def ef(*args):
    env = dict(os.environ, CLINICA_DB=f'Host=127.0.0.1;Port=5432;Database={BANCO};Username={DONO};Password={os.environ["CLINICA_SENHA"]}')
    cmd = ['dotnet', 'ef', *args, '-p', 'src/Clinica.Infrastructure', '-s', 'src/Clinica.Infrastructure', '--no-build']
    r = subprocess.run(cmd, cwd=RAIZ, env=env, capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode != 0:
        raise RuntimeError(f'dotnet ef {args[0]} {args[1]} falhou:\n{r.stdout[-4000:]}\n{r.stderr[-4000:]}')
    return r.stdout


def migrations_do_codigo():
    return sorted(p.stem for p in MIGRATIONS.glob('*.cs')
                  if re.fullmatch(r'\d{14}_\w+', p.stem))


def migrations_da_base():
    ref = os.environ.get('BANCO_BASE_REF', 'origin/main')
    r = subprocess.run(['git', 'ls-tree', '--name-only', ref, '--', 'src/Clinica.Infrastructure/Migrations/'],
                       cwd=RAIZ, capture_output=True, text=True)
    if r.returncode != 0 or not r.stdout.strip():
        return None, ref
    nomes = [pathlib.PurePosixPath(l).stem for l in r.stdout.split()]
    return sorted(n for n in nomes if re.fullmatch(r'\d{14}_\w+', n)), ref


fonte = ATUALIZADOR.read_text(encoding='utf-8')
arvore = ast.parse(fonte)
mapa = next(ast.literal_eval(n.value) for n in ast.walk(arvore)
            if isinstance(n, ast.Assign) and any(getattr(t, 'id', '') == 'arquivos_migracao' for t in n.targets))
ident_src = next(ast.get_source_segment(fonte, n) for n in arvore.body
                 if isinstance(n, ast.FunctionDef) and n.name == 'ident')
ini, fim = fonte.index('conceder=[];revogar=[]'), fonte.index("privado(backup/'permissoes-aplicar.sql'")
trecho_grants = compile(fonte[ini:fim], f'{ATUALIZADOR.name}[conceder]', 'exec')

todas = migrations_do_codigo()
base, ref = migrations_da_base()
alvo = base[-1] if base else todas[-1]
novas = [m for m in todas if base is not None and m not in base]
resumo.update(base_ref=ref, alvo_da_base=alvo, novas_do_pr=novas)
print(f'Base: {ref} → {alvo}. Novas do PR (o .exe aplica ao abrir): {novas or "nenhuma"}')

# 1) Papéis e banco como na produção.
senha = os.environ['CLINICA_SENHA'].replace("'", "''")
psql(f"CREATE ROLE {DONO} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '{senha}';", banco='postgres')
psql(f'CREATE ROLE "{PORTAL}" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;', banco='postgres')
psql(f'CREATE DATABASE {BANCO} OWNER {DONO};', banco='postgres')

# 2) Migrations: as do app como `clinica`; as do mapa do posto como `postgres`, cada script no ponto
#    em que a produção o rodou (logo depois da migration anterior à primeira dele).
#    O que cada script aplica é o que ELE grava no histórico (o fluxos-enfermagem, por exemplo, traz
#    também a DiluicaoUnicaInfusao); script ausente vira um por migration (cada uma foi uma publicação).
grupos = []
for arq in sorted(set(mapa.values())):
    caminho = RAIZ / 'deploy' / 'tablet' / arq
    if caminho.exists():
        texto = caminho.read_text(encoding='utf-8-sig')
        grupos.append((arq, sorted(set(re.findall(r"VALUES \('(\d{14}_\w+)'", texto))), texto))
    else:
        grupos += [(arq, [m], None) for m, a in mapa.items() if a == arq]
for arq, migs, script in sorted(grupos, key=lambda g: (min(g[1]), max(g[1]))):
    aplicadas = set(sql('SELECT "MigrationId" FROM "__EFMigrationsHistory"').split()) \
        if sql("SELECT to_regclass('\"__EFMigrationsHistory\"') IS NOT NULL") == 't' else set()
    faltam = [m for m in migs if m not in aplicadas]
    if not faltam or min(faltam) > alvo:
        continue
    primeira = min(faltam)
    anterior = todas[todas.index(primeira) - 1]
    # `database update` para um alvo já aplicado seria no-op; para um alvo ANTERIOR ao que já está
    # no histórico o EF desfaria migrations. Só avança.
    if anterior not in aplicadas:
        assert not any(a > anterior for a in aplicadas), f'histórico à frente de {anterior}'
        ef('database', 'update', anterior)
    if script is None:
        gerado = SAIDA / f'gerado-{primeira}.sql'
        ef('migrations', 'script', anterior, primeira, '--idempotent', '-o', str(gerado))
        script = gerado.read_text(encoding='utf-8-sig')
        resumo['gerados'].append({'arquivo': arq, 'migration': primeira})
    assert not re.search(r'\b(?:DROP|TRUNCATE)\s|\bDELETE\s+FROM\b', script, re.I), arq
    sql("SET lock_timeout='5s'; SET statement_timeout='60s';\n" + script)
    for m in migs:
        assert sql(f'SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId"=\'{m}\'') == '1', m
    resumo['passos'].append({'como': 'postgres', 'script': arq, 'depois_de': anterior, 'migrations': sorted(migs)})
    print(f'posto: {arq} como postgres depois de {anterior}')
ef('database', 'update', alvo)
resumo['passos'].append({'como': DONO, 'ate': alvo})

# 3) Os GRANTs: o trecho do atualizador, uma vez por migration do mapa e uma sem (idempotente:
#    grant() só concede o que falta, como em cada publicação).
desktop_esperado = sql('SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid=\'"Configuracoes"\'::regclass')
assert desktop_esperado == DONO, desktop_esperado
for migracao in [*sorted(mapa), False]:
    ns = {'sql': sql, 're': re, 'role': PORTAL, 'migracao': migracao}
    exec(ident_src, ns)
    exec(trecho_grants, ns)
    if ns['conceder']:
        sql('BEGIN;\n' + '\n'.join(ns['conceder']) + '\nCOMMIT;')
        resumo['concessoes'] += len(ns['conceder'])
(SAIDA / 'permissoes-aplicadas.txt').write_text(str(resumo['concessoes']), encoding='utf-8')

# 4) A ponte do CRM: o mesmo arquivo e a mesma conferência do deploy de produção.
sys.path.insert(0, str(RAIZ / 'deploy' / 'tablet'))
from regras_publicacao import PAPEL_PONTE, conferencia_papel_ponte, papel_ponte_para_deploy  # noqa: E402
papel = (RAIZ / 'deploy' / 'ponte-crm' / PAPEL_PONTE).read_text(encoding='utf-8-sig')
sql('BEGIN;\n' + papel_ponte_para_deploy(papel) + '\nCOMMIT;')
assert sql(conferencia_papel_ponte(papel)) == '', 'ponte_crm sem concessão'

# 5) As garantias do atualizador sobre o papel do portal continuam valendo aqui.
assert sql(f"SELECT count(*) FROM pg_class WHERE relnamespace='public'::regnamespace AND relowner=(SELECT oid FROM pg_roles WHERE rolname='{PORTAL}')") == '0'
donos = sql("SELECT dono||'='||n FROM (SELECT pg_get_userbyid(relowner) dono, count(*) n FROM pg_class WHERE relnamespace='public'::regnamespace AND relkind='r' GROUP BY 1) t ORDER BY 1")
resumo['tabelas_por_dono'] = donos.splitlines()
(SAIDA / 'montagem.json').write_text(json.dumps(resumo, indent=2, ensure_ascii=False), encoding='utf-8')
print('Tabelas por dono:', ', '.join(resumo['tabelas_por_dono']))
print(f'Concessões aplicadas: {resumo["concessoes"]}; scripts gerados: {[g["arquivo"] for g in resumo["gerados"]]}')

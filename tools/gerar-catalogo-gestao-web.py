#!/usr/bin/env python3
"""Gera o catálogo da GESTÃO WEB a partir do código dos módulos do Gerente Geral (nov/2026).

A gestão no navegador mostra as MESMAS telas do app Gerente Geral. Dois catálogos saem daqui:
  · `catalogo-gestao.json` — o de SEMPRE, em quatro áreas (Gestão, Financeiro, Recepção, Clínico);
  · `catalogo-gestao-v2.json` — o do Gerente v2 (#15), em três áreas (Gestão — a Visão geral, a
    gestão e as finanças, num grupo só, em oito setores e quatro colunas —, Recepção e Clínico). Só abre para quem a chave
    `GerenteV2Navegacao` da clínica alcança (a mesma do app); sem ela, vale o de sempre. O menu do app mora nos módulos WPF
(`Clinica.Modulo.*`, net8.0-windows), que o servidor Linux não carrega. Em vez de uma segunda
lista escrita à mão — a que a próxima tela nova esquece —, este script LÊ os módulos:

  · os itens de menu (`new ItemMenuModulo { … }`: chave, rótulo, permissão, abas, oculto);
  · a tela de cada chave (`CriarTela`: `chave => … typeof(Clinica.Ui.Blazor.Telas.X)`);
  · os destinos do Faturamento, que ele monta por dados (a tabela `Destinos`).

e grava `src/Clinica.Gestao.Web/catalogo-gestao.json` no MESMO formato do `navegacao.json` que
a prévia lê. O `verificar-suite.py` roda este script em modo `--conferir` a cada PR: tela nova
no app que não chegou ao catálogo reprova o CI com a instrução de rodar o script.

Uso:  python3 tools/gerar-catalogo-gestao-web.py            # grava
      python3 tools/gerar-catalogo-gestao-web.py --conferir # só compara (sai 1 se divergir)
"""
import json
import pathlib
import re
import sys

RAIZ = pathlib.Path(__file__).resolve().parents[1]
SRC = RAIZ / 'src'
SAIDA = SRC / 'Clinica.Gestao.Web' / 'catalogo-gestao.json'

# A ordem dos módulos é a do Gerente Geral (src/Clinica.Gerente/App.xaml.cs); a área é o pedido da
# direção: a aba do portal em que as telas do módulo aparecem.
MODULOS = [
    ('Recepcao', 'Recepção'),
    ('Clinico', 'Clínico'),
    ('Financeiro', 'Financeiro'),
    ('Faturamento', 'Financeiro'),
    ('Gerente', 'Gestão'),
]
AREAS = ['Gestão', 'Financeiro', 'Recepção', 'Clínico']
# O catálogo do Gerente v2: Direção, gestão e finanças num grupo só, chamado Gestão (rótulo que já existe).
MODULOS_V2 = [(m, 'Gestão' if a in ('Financeiro', 'Gestão') else a) for m, a in MODULOS]
AREAS_V2 = ['Gestão', 'Recepção', 'Clínico']
SAIDA_V2 = SRC / 'Clinica.Gestao.Web' / 'catalogo-gestao-v2.json'
NAVEGACAO_V2 = SRC / 'Clinica.Desktop.Shell' / 'Modulos' / 'NavegacaoGerenteV2.cs'
TELAS_RETIRADAS = SRC / 'Clinica.Desktop.Shell' / 'Modulos' / 'TelasRetiradas.cs'


def mapa_v2(consts):
    """Os setores do Gerente v2 e os itens escondidos, lidos de `NavegacaoGerenteV2.cs` (a MESMA fonte do app)."""
    t = NAVEGACAO_V2.read_text(encoding='utf-8')
    t = re.sub(r'//[^\n]*', '', t)
    consts = {**consts, 'ChaveDaMesa': '"painel-direcao"'}
    corpo = t[t.index('Mapa ='):]
    corpo = corpo[:corpo.index('\n    ];')]
    setores = []
    for m in re.finditer(r'new\("([^"]+)",\s*"((?:[^"\\]|\\.)*)",\s*GrupoSidebar\.(\w+),\s*"([^"]+)"((?:,\s*\([^)]*\))*)\)', corpo):
        abas = [{'rotulo': texto(a), 'chave': resolver(c, consts)}
                for a, c in re.findall(r'\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*([^)]+?)\s*\)', m.group(5))]
        setores.append({'chave': m.group(1), 'rotulo': texto(m.group(2)), 'grupo': m.group(3), 'abas': abas})
    esc = t[t.index('Escondidos ='):]
    esc = esc[:esc.index('};')]
    escondidos = {resolver(x, consts) for x in re.findall(r'("[^"]+"|ChavesSuite\.\w+)', esc)}
    # As telas que saíram da Gestão e viram abas do Relacionamento da Recepção (rev. 6).
    rel = t[t.index('AbasDoRelacionamento ='):]
    rel = rel[:rel.index('];')]
    abas_rel = [{'rotulo': texto(a), 'chave': c} for a, c in re.findall(r'\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"([^"]+)"\s*\)', rel)]
    chave_rel = re.search(r'ChaveDoRelacionamento\s*=\s*"([^"]+)"', t).group(1)
    # Na gestão web a Recepção mostra de novo a Agenda dela (no app ela segue escondida: ver o C#).
    rec = t[t.index('NaRecepcaoDaWeb ='):]
    rec = rec[:rec.index('};')]
    na_recepcao = set(re.findall(r'"([^"]+)"', rec))
    # Os rótulos que a v2 troca ("Marcar" → "Marcar atendimento").
    # As telas que a v2 não carrega (nem busca, nem endereço).
    fora = t[t.index('ForaDaV2 ='):]
    fora = fora[:fora.index('};')]
    fora_da_v2 = {resolver(x, consts) for x in re.findall(r'("[^"]+"|ChavesSuite\.\w+)', fora)}
    # As telas que saíram da Gestão: o endereço antigo abre o destino (nem linha, nem aba, nem busca).
    sub = t[t.index('Substituidas ='):]
    sub = sub[:sub.index('};')]
    substituidas = dict(re.findall(r'\{\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\}', sub))
    rot = t[t.index('Rotulos ='):]
    rot = rot[:rot.index('};')]
    rotulos = {c: texto(r) for c, r in re.findall(r'\{\s*"([^"]+)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\}', rot)}
    # As telas de um setor que não são aba dele (D23): a busca as acha com o setor no caminho.
    ata = t[t.index('Atalhos ='):]
    ata = ata[:ata.index('];')]
    atalhos = re.findall(r'\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\)', ata)
    # As quatro colunas do menu Gestão e as ações do Ctrl K (21/12/2026).
    col = t[t.index('Colunas ='):]
    col = col[:col.index('];')]
    colunas = {s: (texto(c), texto(d)) for c, s, d in re.findall(
        r'\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"([^"]+)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\)', col)}
    for st in setores:
        if st['chave'] not in colunas:
            raise ValueError(f'Setor sem coluna em NavegacaoGerenteV2.Colunas: {st["chave"]}')
        st['coluna'], st['descricao'] = colunas[st['chave']]
    if len(colunas) != len(setores):
        raise ValueError('NavegacaoGerenteV2.Colunas cita um setor que não está no Mapa')
    aco = t[t.index('Acoes ='):]
    aco = aco[:aco.index('];')]
    acoes = [{'id': i, 'rotulo': texto(r), 'tela': c, 'requerAlgum': sorted(re.findall(r'Permissao\.(\w+)', p)),
              'palavras': [x.strip() for x in texto(w).split(',')]}
             for i, r, c, p, w in re.findall(
                 r'new\("([^"]+)",\s*"((?:[^"\\]|\\.)*)",\s*"([^"]+)",\s*([^"]+?),\s*"((?:[^"\\]|\\.)*)"\)', aco)]
    return (setores, acoes), escondidos - na_recepcao, (chave_rel, abas_rel), rotulos, fora_da_v2, atalhos, substituidas


def texto(s):
    """Literal C# "…" (com \\uXXXX) para texto."""
    return json.loads('"' + s + '"')


def constantes(arquivo, prefixo=''):
    out = {}
    for m in re.finditer(r'const\s+string\s+(\w+)\s*=\s*([^;]+);', arquivo):
        out[prefixo + m.group(1)] = m.group(2).strip()
    return out


def resolver(expr, consts, visto=None):
    expr = expr.strip()
    visto = visto or set()
    if expr.startswith('"'):
        return texto(expr[1:-1])
    if expr in visto:
        raise ValueError(f'Constante circular: {expr}')
    visto.add(expr)
    if expr in consts:
        return resolver(consts[expr], consts, visto)
    if '.' in expr:
        # Constante de outra classe (ex.: Clinica.Application.Servicos.ConversaNoCrm.ChaveDaAba):
        # procura `const string Nome` no arquivo que declara a classe.
        classe, nome = expr.split('.')[-2:]
        for arq in SRC.rglob('*.cs'):
            if '/bin/' in str(arq) or '/obj/' in str(arq):
                continue
            t = arq.read_text(encoding='utf-8', errors='ignore')
            if re.search(r'\b(class|record)\s+' + classe + r'\b', t):
                m = re.search(r'const\s+string\s+' + nome + r'\s*=\s*([^;]+);', t)
                if m:
                    return resolver(m.group(1), {**consts, **constantes(t)}, visto)
    raise ValueError(f'Constante não resolvida: {expr}')


def blocos(arquivo, abertura):
    """Os blocos `{ … }` que seguem cada `abertura` (com chaves balanceadas)."""
    for m in re.finditer(re.escape(abertura), arquivo):
        i = arquivo.index('{', m.end())
        profundidade = 0
        for j in range(i, len(arquivo)):
            if arquivo[j] == '{':
                profundidade += 1
            elif arquivo[j] == '}':
                profundidade -= 1
                if profundidade == 0:
                    yield arquivo[i + 1:j]
                    break


def permissoes(corpo, campo):
    m = re.search(campo + r'\s*=\s*([^,}\n]+)', corpo)
    if not m:
        return []
    return sorted(re.findall(r'Permissao\.(\w+)', m.group(1)))


def item(corpo, consts):
    chave = resolver(re.search(r'\bChave\s*=\s*([^,}\n]+)', corpo).group(1), consts)
    rotulo = texto(re.search(r'\bRotulo\s*=\s*"((?:[^"\\]|\\.)*)"', corpo).group(1))
    desc = re.search(r'\bDescricao\s*=\s*"((?:[^"\\]|\\.)*)"', corpo)
    perfil = re.search(r'PerfilExclusivo\s*=\s*PerfilAcesso\.(\w+)', corpo)
    abas = [{'rotulo': texto(a), 'chave': resolver(c, consts)}
            for a, c in re.findall(r'new\s+AbaMenu\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*([^)]+?)\s*\)', corpo)]
    return {
        'chave': chave, 'rotulo': rotulo, 'descricao': texto(desc.group(1)) if desc else None,
        'oculto': bool(re.search(r'\bOculto\s*=\s*true', corpo)),
        'requer': permissoes(corpo, r'\bRequer'), 'requerAlgum': permissoes(corpo, r'\bRequerAlgum'),
        'perfilExclusivo': perfil.group(1) if perfil else None, 'abas': abas,
        # Só para ordenar a barra (não vai ao JSON): o item "Inicial" do módulo abre a área, como no shell.
        '_inicial': bool(re.search(r'\bInicial\s*=\s*true', corpo)),
    }


def telas(arquivo, consts):
    """chave -> componente, pelo `CriarTela` do módulo."""
    m = re.search(r'CriarTela\(string chave, IServiceProvider servicos\)\s*=>\s*chave switch\s*\{(.*?)\n\s*\};', arquivo, re.S)
    out = {}
    if not m:
        return out
    corpo = re.sub(r'//[^\n]*', '', m.group(1))
    for braco in re.split(r',\s*\n', corpo):
        if '=>' not in braco:
            continue
        esquerda, direita = braco.split('=>', 1)
        if esquerda.strip() == '_':
            continue
        tipo = re.search(r'typeof\(Clinica\.Ui\.Blazor\.Telas\.(\w+)\)', direita)
        if not tipo and 'TelaDoPaciente(' in direita:
            tipo = re.match(r'(\w+)', 'TelaDoPaciente')
        for c in re.split(r'\s+or\s+', esquerda.strip()):
            out[resolver(c, consts)] = tipo.group(1) if tipo else None
    return out


def faturamento(arquivo, consts):
    """O módulo do Faturamento monta o menu por dados (a tabela `Destinos`)."""
    destinos = []
    for chave, rotulo, tipo, perm in re.findall(
            r'\(\s*("[^"]+"|ChavesSuite\.\w+)\s*,\s*"((?:[^"\\]|\\.)*)"\s*,\s*typeof\((\w+)\)\s*,\s*Permissao\.(\w+)\s*,', arquivo):
        destinos.append((resolver(chave, consts), texto(rotulo), tipo, perm))
    pai = re.search(r'Chave\s*=\s*(ChavesSuite\.\w+)\s*,\s*Rotulo\s*=\s*"([^"]+)"', arquivo)
    resumo = re.search(r'new AbaMenu\("([^"]+)",\s*"([^"]+)"\)', arquivo)
    take = int(re.search(r'Destinos\.Take\((\d+)\)', arquivo).group(1))
    itens = [{
        'chave': resolver(pai.group(1), consts), 'rotulo': texto(pai.group(2)), 'descricao': None, 'oculto': False,
        'requer': ['VerFaturamento'], 'requerAlgum': [], 'perfilExclusivo': None,
        'abas': [{'rotulo': resumo.group(1), 'chave': resumo.group(2)}]
                + [{'rotulo': r, 'chave': c} for c, r, _, _ in destinos[:take]],
    }]
    for c, r, _, p in destinos:
        itens.append({'chave': c, 'rotulo': r, 'descricao': None, 'oculto': False, 'requer': [p],
                      'requerAlgum': [], 'perfilExclusivo': None, 'abas': []})
    return itens, {c: t for c, _, t, _ in destinos}


def telas_retiradas():
    """As telas que saíram do sistema inteiro (`TelasRetiradas.cs`): valem nos dois catálogos."""
    t = re.sub(r'//[^\n]*', '', TELAS_RETIRADAS.read_text(encoding='utf-8'))
    return dict(re.findall(r'\{\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\}', t))


def gerar(modulos=MODULOS, areas=AREAS, v2=False):
    consts = constantes((SRC / 'Clinica.Desktop.Shell/Modulos/ChavesSuite.cs').read_text(encoding='utf-8'), 'ChavesSuite.')
    itens, componentes, area_de = {}, {}, {}
    # D156: o item que o módulo publica e cuja chave já é de OUTRA área (a dedupe do Gerente). O Gerente vê
    # a linha uma vez só; quem só tem esta área (o Profissional no Clínico) precisa dele, com as abas do módulo.
    do_app = {}
    for modulo, area in modulos:
        arquivo = (SRC / f'Clinica.Modulo.{modulo}/Modulo/Modulo{modulo}.cs').read_text(encoding='utf-8')
        locais = {**consts, **constantes(arquivo)}
        # ChavesSuite.X aparece também como "ChavesSuite.X" dentro das constantes locais.
        if modulo == 'Faturamento':
            lista, mapa = faturamento(arquivo, locais)
        else:
            lista = [item(c, locais) for c in blocos(arquivo, 'new ItemMenuModulo')]
            mapa = telas(arquivo, locais)
        for k, v in mapa.items():
            if v and k not in componentes:
                componentes[k] = v
        for i in lista:
            # Como o shell do Gerente: a mesma chave publicada por dois módulos vira UMA linha (a do primeiro).
            if i['chave'] in itens:
                if area_de[i['chave']] != area and not i['oculto']:
                    do_app.setdefault(area, []).append((i['chave'], [a['chave'] for a in i['abas']]))
                continue
            itens[i['chave']] = i
            area_de[i['chave']] = area
    for i in itens.values():
        i['componente'] = componentes.get(i['chave'])
    # Sobre uma CÓPIA: a aba que não é item cria um item oculto dentro do próprio dicionário.
    for i in list(itens.values()):
        for a in i['abas']:
            if a['chave'] not in itens:
                # Aba cuja chave não é item de menu (só destino): vira item oculto, para a navegação a achar.
                itens[a['chave']] = {'chave': a['chave'], 'rotulo': a['rotulo'], 'descricao': None, 'oculto': True,
                                     'requer': i['requer'], 'requerAlgum': i['requerAlgum'], 'perfilExclusivo': None,
                                     'abas': [], 'componente': componentes.get(a['chave'])}
                area_de[a['chave']] = area_de[i['chave']]
    if v2:
        # O Gerente v2: os setores do mapa viram itens (as abas vêm da mesma fonte que o app) e os compostos antigos saem.
        (setores, acoes), escondidos, (chave_rel, abas_rel), rotulos, fora_da_v2, atalhos, substituidas = mapa_v2(consts)
        for chave in fora_da_v2 | set(substituidas):
            itens.pop(chave, None)
            for i in itens.values():
                i['abas'] = [a for a in i['abas'] if a['chave'] != chave]
        for chave in escondidos:
            if chave in itens:
                itens[chave]['oculto'] = True
        for chave, rotulo in rotulos.items():
            if chave in itens:
                itens[chave]['rotulo'] = rotulo
        if chave_rel in itens:
            ja = {a['chave'] for a in itens[chave_rel]['abas']}
            itens[chave_rel]['abas'] = itens[chave_rel]['abas'] + [a for a in abas_rel if a['chave'] in itens and a['chave'] not in ja]
        # O atalho é de uma tela que existe, sem linha na barra e que não é aba de setor: senão seria a segunda porta.
        das_abas = {a['chave'] for st in setores for a in st['abas']}
        for velha, nova in substituidas.items():
            if nova not in itens or nova in substituidas or nova in fora_da_v2:
                raise ValueError(f'Destino inválido em NavegacaoGerenteV2.Substituidas: ({velha}, {nova})')
        for a in acoes:
            if a['tela'] not in itens:
                raise ValueError(f'Ação sem tela em NavegacaoGerenteV2.Acoes: {a["id"]} ({a["tela"]})')
        for setor, chave in atalhos:
            if setor not in {st['chave'] for st in setores} or chave not in itens or not itens[chave]['oculto'] or chave in das_abas:
                raise ValueError(f'Atalho inválido em NavegacaoGerenteV2.Atalhos: ({setor}, {chave})')
        for st in setores:
            base = [itens[a['chave']] for a in st['abas'] if a['chave'] in itens]
            sem_exigencia = any(not (b['requer'] or b['requerAlgum']) for b in base)
            bits = sorted({x for b in base for x in b['requer'] + b['requerAlgum']})
            itens[st['chave']] = {
                'chave': st['chave'], 'rotulo': st['rotulo'], 'descricao': st['descricao'], 'coluna': st['coluna'], 'oculto': False,
                'requer': [], 'requerAlgum': [] if sem_exigencia else bits, 'perfilExclusivo': None,
                'abas': st['abas'], 'componente': None, '_inicial': st['chave'] == setores[0]['chave'],
            }
            do_setor = [{'rotulo': itens[c]['rotulo'], 'chave': c} for s, c in atalhos if s == st['chave']]
            if do_setor:
                itens[st['chave']]['atalhos'] = do_setor
            area_de[st['chave']] = 'Gestão'
    # Na barra: o item visível que não é aba de outro item visível (a aba já aparece dentro do pai).
    visiveis = [i for i in itens.values() if not i['oculto']]
    abas_de_visiveis = {a['chave'] for i in visiveis for a in i['abas'] if len(i['abas']) > 1 or v2}
    barra = []
    for area in areas:
        # O item "Inicial" (o Início da Recepção, o Painel da direção) vem PRIMEIRO na área, como no shell
        # (ShellViewModel ordena pelo Inicial): antes, "Pagamentos" aparecia acima de "Início" (R1-D8).
        lista = [i['chave'] for i in sorted(visiveis, key=lambda i: not i.get('_inicial'))
                 if area_de[i['chave']] == area and i['chave'] not in abas_de_visiveis]
        # No v2 a Visão geral abre o grupo único (a Direção deixa de ser um grupo à parte).
        if v2 and area == 'Gestão':
            ordem = [st['chave'] for st in setores]
            lista = ordem + [c for c in lista if c not in ordem]
        grupo = {'rotulo': area, 'direto': None, 'itens': lista}
        proprios = []
        for c, abas in do_app.get(area, []):
            # A aba de um item visível já aparece dentro do pai (a mesma regra da barra), e a chave entra uma vez.
            if c in itens and not itens[c]['oculto'] and c not in lista and c not in abas_de_visiveis \
                    and c not in {x['chave'] for x in proprios}:
                proprios.append({'chave': c, 'abas': [a for a in abas if a in itens]})
        if proprios:
            grupo['doApp'] = proprios
        barra.append(grupo)
    for i in itens.values():
        i.pop('_inicial', None)
    app = {
        'app': 'gestao', 'nome': 'Gestão', 'perfil': 'Gerente', 'barra': barra,
        'itens': sorted(itens.values(), key=lambda i: i['chave']),
    }
    retiradas = telas_retiradas()
    for velha, nova in retiradas.items():
        if velha in itens or nova not in itens:
            raise ValueError(f'Tela retirada inválida em TelasRetiradas.Destinos: ({velha}, {nova})')
    app['substituidas'] = dict(sorted({**(substituidas if v2 else {}), **retiradas}.items()))
    app['retiradas'] = sorted(retiradas)
    if v2:
        app['acoes'] = acoes
    return [app]


def main():
    pares = [(SAIDA, gerar()), (SAIDA_V2, gerar(MODULOS_V2, AREAS_V2, v2=True))]
    if '--conferir' in sys.argv:
        ruim = 0
        for caminho, dados in pares:
            novo = json.dumps(dados, ensure_ascii=False, indent=1) + '\n'
            atual = caminho.read_text(encoding='utf-8') if caminho.exists() else ''
            if atual != novo:
                print(f'catálogo da gestão web desatualizado ({caminho.name}): rode python3 tools/gerar-catalogo-gestao-web.py '
                      'e faça o commit', file=sys.stderr)
                ruim = 1
        return ruim
    for caminho, dados in pares:
        caminho.parent.mkdir(parents=True, exist_ok=True)
        caminho.write_text(json.dumps(dados, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
        print(f'catálogo gravado: {caminho.relative_to(RAIZ)}')
    return 0


if __name__ == '__main__':
    sys.exit(main())

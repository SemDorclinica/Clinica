"""Semeia o domínio de atualização (bucket R2) com a versão atual de cada canal (dez/2026).

Copia, do GitHub de antes (lucaszaous-creator/clinica-atualizacoes), a ÚLTIMA release de cada um dos
cinco canais para a raiz do bucket — o mesmo layout que o `vpk upload s3` do release.yml grava:

    releases.<canal>.json                       o índice (só a versão copiada)
    <PackId>-<versão>[-<canal>]-full.nupkg      o pacote, conferido pelo SHA-256 do índice
    <PackId>-<canal>-Setup.exe                  o instalador (máquina nova)
    <PackId>-<canal>-Portable.zip               a versão portátil, quando houver

O índice só sobe DEPOIS do pacote. Canal que o bucket já serve na mesma versão ou maior é pulado:
semear nunca recua um canal que o release.yml já publicou. Rodar de novo é seguro.

Uso (no Actions: workflow "Semear o domínio de atualização"; localmente, com as mesmas variáveis):
    R2_ACCOUNT_ID=… R2_ACCESS_KEY_ID=… R2_SECRET_ACCESS_KEY=… R2_BUCKET=clinica-atualizacoes \
      python3 tools/semear-atualizacoes-r2.py [--canais recepcao,gerente] [--simular]
Precisa do AWS CLI (já vem no runner do GitHub). Nenhum segredo é impresso.
"""
import argparse
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import tempfile
import urllib.error
import urllib.request

ORIGEM = 'lucaszaous-creator/clinica-atualizacoes'
DOMINIO = 'https://atualizacoes.clinicasemdormacae.com.br'
CANAIS = {'win': ('v', 'Clinica.Faturamento'), 'recepcao': ('recepcao-v', 'Clinica.Recepcao'),
          'financeiro': ('financeiro-v', 'Clinica.Financeiro'), 'gerente': ('gerente-v', 'Clinica.Gerente'),
          'clinico': ('clinico-v', 'Clinica.Clinico')}


def versao(texto):
    return tuple(int(p) for p in texto.split('.'))


def baixar(url, destino=None):
    cabecalhos = {'User-Agent': 'clinica-semear-r2', 'Accept': 'application/vnd.github+json'}
    if url.startswith('https://api.github.com/') and os.environ.get('GITHUB_TOKEN'):
        cabecalhos['Authorization'] = 'Bearer ' + os.environ['GITHUB_TOKEN']
    pedido = urllib.request.Request(url, headers=cabecalhos)
    with urllib.request.urlopen(pedido, timeout=600) as resposta:
        if destino is None:
            return resposta.read()
        with open(destino, 'wb') as arquivo:
            while bloco := resposta.read(1 << 20):
                arquivo.write(bloco)


def ultimas_por_canal():
    releases = []
    for pagina in range(1, 21):
        lote = json.loads(baixar(f'https://api.github.com/repos/{ORIGEM}/releases?per_page=100&page={pagina}'))
        releases += lote
        if len(lote) < 100:
            break
    else:
        raise RuntimeError('Lista de releases maior que o limite: nada foi semeado.')
    melhores = {}
    for r in releases:
        if r['draft'] or r['prerelease']:
            continue
        for canal, (prefixo, _) in CANAIS.items():
            m = re.fullmatch(re.escape(prefixo) + r'(\d+\.\d+\.\d+)', r['tag_name'])
            if m and (canal not in melhores or versao(m.group(1)) > versao(melhores[canal][0])):
                melhores[canal] = (m.group(1), r)
    return melhores


class Bucket:
    def __init__(self, simular):
        faltam = [n for n in ('R2_ACCOUNT_ID', 'R2_ACCESS_KEY_ID', 'R2_SECRET_ACCESS_KEY', 'R2_BUCKET') if not os.environ.get(n)]
        if faltam:
            sys.exit('Faltam as variáveis: ' + ', '.join(faltam))
        self.simular = simular
        self.nome = os.environ['R2_BUCKET']
        self.endpoint = f"https://{os.environ['R2_ACCOUNT_ID']}.r2.cloudflarestorage.com"
        self.env = dict(os.environ, AWS_ACCESS_KEY_ID=os.environ['R2_ACCESS_KEY_ID'],
                        AWS_SECRET_ACCESS_KEY=os.environ['R2_SECRET_ACCESS_KEY'], AWS_DEFAULT_REGION='auto')

    def ler(self, chave):
        r = subprocess.run(['aws', 's3', 'cp', f's3://{self.nome}/{chave}', '-', '--endpoint-url', self.endpoint],
                           env=self.env, capture_output=True)
        if r.returncode != 0:
            if b'404' in r.stderr or b'NoSuchKey' in r.stderr or b'Not Found' in r.stderr:
                return None
            raise RuntimeError(f'Leitura de {chave} no bucket falhou (código {r.returncode}).')
        return r.stdout

    def gravar(self, arquivo, chave, tipo):
        if self.simular:
            print(f'  [simulação] gravaria {chave}', flush=True)
            return
        subprocess.run(['aws', 's3', 'cp', str(arquivo), f's3://{self.nome}/{chave}', '--endpoint-url', self.endpoint,
                        '--content-type', tipo, '--only-show-errors'], env=self.env, check=True)


def semear(canal, versao_txt, release, bucket, pasta):
    pacote_id = CANAIS[canal][1]
    nome_indice = f'releases.{canal}.json'
    existente = bucket.ler(nome_indice)
    if existente:
        no_bucket = [a['Version'] for a in json.loads(existente)['Assets'] if a.get('Type') == 'Full']
        if no_bucket and max(map(versao, no_bucket)) >= versao(versao_txt):
            print(f'{canal}: o domínio já serve {max(no_bucket, key=versao)} (≥ {versao_txt}); pulado.', flush=True)
            return
    assets = {a['name']: a for a in release['assets']}
    indice = json.loads(baixar(assets[nome_indice]['browser_download_url']))
    # Só o pacote integral DESTA versão deste app (a âncora do GitHub de antes guarda espelhos de outros canais).
    entradas = [a for a in indice['Assets'] if a['PackageId'] == pacote_id and a['Type'] == 'Full' and a['Version'] == versao_txt]
    if len(entradas) != 1:
        raise RuntimeError(f'{canal}: o índice de {release["tag_name"]} não tem exatamente um pacote integral {versao_txt}.')
    entrada = entradas[0]
    nome = entrada['FileName']
    assert pathlib.PurePath(nome).name == nome and nome.endswith('-full.nupkg')
    arquivo = pasta / nome
    baixar(assets[nome]['browser_download_url'], arquivo)
    assert arquivo.stat().st_size == entrada['Size'], f'{nome}: tamanho diferente do índice'
    sha = hashlib.sha256()
    with open(arquivo, 'rb') as f:
        while bloco := f.read(1 << 20):
            sha.update(bloco)
    assert sha.hexdigest().lower() == entrada['SHA256'].lower(), f'{nome}: SHA-256 diferente do índice'
    bucket.gravar(arquivo, nome, 'application/octet-stream')
    arquivo.unlink()
    for extra, tipo in ((f'{pacote_id}-{canal}-Setup.exe', 'application/vnd.microsoft.portable-executable'),
                        (f'{pacote_id}-{canal}-Portable.zip', 'application/zip')):
        if extra not in assets:
            print(f'  {canal}: sem {extra} na release; seguindo.', flush=True)
            continue
        caminho = pasta / extra
        baixar(assets[extra]['browser_download_url'], caminho)
        assert caminho.stat().st_size == assets[extra]['size'], f'{extra}: tamanho diferente do GitHub'
        bucket.gravar(caminho, extra, tipo)
        caminho.unlink()
    caminho_indice = pasta / nome_indice
    caminho_indice.write_text(json.dumps({'Assets': [entrada]}, ensure_ascii=False), encoding='utf-8')
    bucket.gravar(caminho_indice, nome_indice, 'application/json')  # o índice por último
    print(f'{canal}: {versao_txt} semeado ({nome}).', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--canais', default=','.join(CANAIS))
    parser.add_argument('--simular', action='store_true', help='Lê e confere tudo, mas não grava no bucket.')
    args = parser.parse_args()
    pedidos = [c.strip() for c in args.canais.split(',') if c.strip()]
    desconhecidos = set(pedidos) - set(CANAIS)
    if desconhecidos:
        sys.exit('Canais desconhecidos: ' + ', '.join(sorted(desconhecidos)))
    bucket = Bucket(args.simular)
    melhores = ultimas_por_canal()
    with tempfile.TemporaryDirectory() as tmp:
        for canal in pedidos:
            if canal not in melhores:
                print(f'{canal}: sem release no GitHub de antes; pulado.', flush=True)
                continue
            semear(canal, *melhores[canal], bucket, pathlib.Path(tmp))
    if not args.simular:
        # Confere pelo domínio público, como o app lê.
        for canal in pedidos:
            try:
                dados = json.loads(baixar(f'{DOMINIO}/releases.{canal}.json'))
                print(f'conferência {canal}: o domínio lista ' + ', '.join(a['Version'] for a in dados['Assets'] if a['Type'] == 'Full'), flush=True)
            except urllib.error.HTTPError as erro:
                print(f'::warning::conferência {canal}: o domínio respondeu {erro.code}', flush=True)


if __name__ == '__main__':
    main()

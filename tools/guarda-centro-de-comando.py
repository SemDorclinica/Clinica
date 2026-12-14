#!/usr/bin/env python3
"""A guarda do centro de comando do Gerente (dez/2026, docs/gerente-centro-de-comando.md).

Grava tests/Clinica.Tests/CentroDeComando/guarda-base.txt: a impressão digital (SHA-256) de cada
pasta de src/, tests/ e .github/ NA MAIN, fora as pastas próprias do centro e os arquivos da lista
justificada (guarda-permitidos.txt). O teste GuardaDoCentroDeComandoTests refaz a conta sobre o
disco e reprova se outro módulo mudou.

    python3 tools/guarda-centro-de-comando.py               # contra origin/main
    python3 tools/guarda-centro-de-comando.py --ref <sha>   # contra outro commit
    python3 tools/guarda-centro-de-comando.py --conferir    # o disco bate com a base gravada?

Quando a main andar (outro PR entrou), traga a main para o branch e grave de novo: o CI do PR
testa a árvore da FUSÃO, e a base tem de ser a main de agora.

A conta (a mesma do teste, em C#): arquivo -> sha256 do conteúdo sem '\\r' (o checkout do Windows
troca LF por CRLF); grupo = os três primeiros segmentos do caminho; grupo -> sha256 das linhas
"caminho\\0hash\\n" em ordem ordinal. Pastas bin/, obj/, TestResults/, node_modules/ ficam fora.
"""
import argparse
import hashlib
import os
import subprocess
import sys

RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PASTA = os.path.join(RAIZ, "tests", "Clinica.Tests", "CentroDeComando")
BASE = os.path.join(PASTA, "guarda-base.txt")
PERMITIDOS = os.path.join(PASTA, "guarda-permitidos.txt")
RAIZES = ("src/", "tests/", ".github/")
FORA = {"bin", "obj", "TestResults", "node_modules", ".vs"}


def permitidos():
    pastas, arquivos = [], set()
    with open(PERMITIDOS, encoding="utf-8") as f:
        for linha in f:
            linha = linha.strip()
            if not linha or linha.startswith("#"):
                continue
            caminho, _, justificativa = linha.partition("|")
            caminho = caminho.strip()
            if not justificativa.strip():
                sys.exit(f"sem justificativa em guarda-permitidos.txt: {caminho}")
            (pastas.append(caminho) if caminho.endswith("/") else arquivos.add(caminho))
    return pastas, arquivos


def protegido(caminho, pastas, arquivos):
    if not caminho.startswith(RAIZES):
        return False
    if any(p in FORA for p in caminho.split("/")[:-1]):
        return False
    if caminho in arquivos or any(caminho.startswith(p) for p in pastas):
        return False
    return True


def grupo(caminho):
    partes = caminho.split("/")
    return "/".join(partes[:3]) if len(partes) > 3 else "/".join(partes[:-1])


def hash_conteudo(dados):
    return hashlib.sha256(dados.replace(b"\r", b"")).hexdigest()


def resumir(arquivos_e_hashes):
    grupos = {}
    for caminho, h in arquivos_e_hashes:
        grupos.setdefault(grupo(caminho), []).append((caminho, h))
    saida = {}
    for g, itens in grupos.items():
        itens.sort(key=lambda x: x[0].encode("utf-16-be"))
        texto = "".join(f"{c}\0{h}\n" for c, h in itens)
        saida[g] = (len(itens), hashlib.sha256(texto.encode("utf-8")).hexdigest())
    return saida


def do_git(ref, pastas, arquivos):
    lista = subprocess.run(["git", "-C", RAIZ, "ls-tree", "-r", "-z", "--full-tree", ref],
                           check=True, capture_output=True).stdout.split(b"\0")
    alvos = []
    for item in lista:
        if not item:
            continue
        meta, caminho = item.split(b"\t", 1)
        modo, tipo, sha = meta.split(b" ")
        caminho = caminho.decode("utf-8")
        if tipo == b"blob" and modo != b"120000" and protegido(caminho, pastas, arquivos):
            alvos.append((caminho, sha.decode()))
    proc = subprocess.Popen(["git", "-C", RAIZ, "cat-file", "--batch"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
    resultado = []
    for caminho, sha in alvos:
        proc.stdin.write(sha.encode() + b"\n")
        proc.stdin.flush()
        cabecalho = proc.stdout.readline().split()
        tamanho = int(cabecalho[2])
        dados = proc.stdout.read(tamanho)
        proc.stdout.read(1)
        resultado.append((caminho, hash_conteudo(dados)))
    proc.stdin.close()
    proc.wait()
    return resultado


def do_disco(pastas, arquivos):
    resultado = []
    for raiz in RAIZES:
        base = os.path.join(RAIZ, raiz)
        for dirpath, dirnames, filenames in os.walk(base):
            dirnames[:] = [d for d in dirnames if d not in FORA]
            for nome in filenames:
                cheio = os.path.join(dirpath, nome)
                if os.path.islink(cheio):
                    continue
                caminho = os.path.relpath(cheio, RAIZ).replace(os.sep, "/")
                if protegido(caminho, pastas, arquivos):
                    with open(cheio, "rb") as f:
                        resultado.append((caminho, hash_conteudo(f.read())))
    return resultado


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", default="origin/main")
    ap.add_argument("--conferir", action="store_true")
    args = ap.parse_args()
    pastas, arquivos = permitidos()
    if args.conferir:
        esperado = {}
        with open(BASE, encoding="utf-8") as f:
            for linha in f:
                if linha.startswith("#") or not linha.strip():
                    continue
                g, n, h = linha.rstrip("\n").split("\t")
                esperado[g] = (int(n), h)
        atual = resumir(do_disco(pastas, arquivos))
        diferentes = sorted(set(esperado) ^ set(atual) | {g for g in esperado if g in atual and esperado[g] != atual[g]})
        for g in diferentes:
            print(f"mudou: {g}")
        sys.exit(1 if diferentes else 0)
    sha = subprocess.run(["git", "-C", RAIZ, "rev-parse", args.ref], check=True, capture_output=True, text=True).stdout.strip()
    resumo = resumir(do_git(args.ref, pastas, arquivos))
    with open(BASE, "w", encoding="utf-8", newline="\n") as f:
        f.write("# Gerado por tools/guarda-centro-de-comando.py — não edite à mão.\n")
        f.write(f"# base: {sha}\n")
        f.write("# grupo<TAB>arquivos<TAB>sha256\n")
        for g in sorted(resumo, key=lambda s: s.encode("utf-16-be")):
            n, h = resumo[g]
            f.write(f"{g}\t{n}\t{h}\n")
    print(f"guarda gravada contra {sha[:10]}: {len(resumo)} grupos, {sum(n for n, _ in resumo.values())} arquivos")


if __name__ == "__main__":
    main()

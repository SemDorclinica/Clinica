#!/usr/bin/env bash
# O ACESSO PRÓPRIO DOS APPS DE COMPUTADOR À HOMOLOGAÇÃO (dez/2026, X2-A1 e X2-D1; docs/homologacao.md).
# Rode como root, de dentro de um clone do repositório:   bash deploy/vps/instalar-desktop-hml.sh
# Rode de novo depois de recriar a homologação (o banco novo nasce todo do postgres).
#
# O que faz, SÓ no banco de homologação (cada passo confere antes; pode rodar de novo):
#   1. papel clinica-desktop-hml com a forma do "clinica" da produção (papel-desktop-hml.sql);
#   2. a senha dele: gerada AQUI na primeira vez, guardada só em /etc/clinica-desktop-hml/desktop.env
#      (root, 0600) e entregue ao banco como verificador SCRAM — a senha não passa por argumento,
#      log nem saída;
#   3. a gestão de homologação de novo, agora com o papel dos apps como dono, e já no MÍNIMO
#      (papel-gestao.sql + gestao-privilegio-minimo.sql);
#   4. as provas: o papel não alcança o banco da produção e entra no de homologação com a senha.
# NÃO toca: o banco da produção, o pg_hba.conf (o cluster é o mesmo da produção; a entrada é por
# 127.0.0.1, que o pg_hba já aceita com senha — de fora, pelo túnel SSH), serviços.
set -euo pipefail
[ "$(id -u)" -eq 0 ] || { echo "rode como root (sudo -i)" >&2; exit 1; }
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
PORTA=45432
PRODUCAO=clinica
ROLE=clinica-desktop-hml
GESTAO=clinica-gestao-hml
CONF=/etc/clinica-desktop-hml
passo() { echo; echo "== $*"; }
sqlp() { sudo -u postgres psql -p "$PORTA" -X -q -v ON_ERROR_STOP=1 "$@"; }

passo "Conferências"
for f in deploy/vps/papel-desktop-hml.sql deploy/gestao/papel-gestao.sql deploy/gestao/gestao-privilegio-minimo.sql; do
  [ -f "$REPO/$f" ] || { echo "rode de dentro do clone do repositório: falta $f" >&2; exit 1; }
done
BANCO=$(grep -oE 'Database=clinica_posto_hml_[0-9]{8};' /etc/clinica-posto-hml/portal.env | sort -u)
[ "$(printf '%s\n' "$BANCO" | grep -c .)" -eq 1 ] || { echo "portal.env da homologação sem um Database=clinica_posto_hml_AAAAMMDD; único" >&2; exit 1; }
BANCO=${BANCO#Database=}; BANCO=${BANCO%;}
[ "$BANCO" != "$PRODUCAO" ] || exit 1
echo "banco de homologação: $BANCO"
sqlp -d "$BANCO" -Atc "select 1 from pg_roles where rolname='$GESTAO'" | grep -q 1 \
  || { echo "instale antes a gestão de homologação (deploy/vps/instalar-gestao-hml.sh)" >&2; exit 1; }

passo "1. Papel dos apps no banco de homologação"
# Pela entrada: o postgres não precisa ler o clone.
sqlp -d "$BANCO" -v banco="$BANCO" -f - < "$REPO/deploy/vps/papel-desktop-hml.sql"

passo "2. Senha (só no $CONF/desktop.env; nunca na saída)"
install -d -m 0700 -o root -g root "$CONF"
umask 077
python3 - "$CONF/desktop.env" "$ROLE" <<'PY' | sqlp -d "$BANCO" -f -
import base64, hashlib, hmac, os, secrets, string, sys
caminho, papel = sys.argv[1], sys.argv[2]
senha = None
if os.path.exists(caminho):
    for linha in open(caminho, encoding="utf-8"):
        if linha.startswith("CLINICA_DESKTOP_HML_SENHA="):
            senha = linha.split("=", 1)[1].strip()
if not senha:
    senha = "".join(secrets.choice(string.ascii_letters + string.digits) for _ in range(40))
    fd = os.open(caminho, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        f.write("# Senha do papel clinica-desktop-hml (apps de computador -> banco de homologação). Só root.\n")
        f.write("CLINICA_DESKTOP_HML_SENHA=" + senha + "\n")
# Verificador SCRAM-SHA-256 (RFC 5802/7677), o mesmo formato que o próprio Postgres grava.
sal, it = os.urandom(16), 4096
salgada = hashlib.pbkdf2_hmac("sha256", senha.encode(), sal, it)
cliente = hmac.new(salgada, b"Client Key", hashlib.sha256).digest()
servidor = hmac.new(salgada, b"Server Key", hashlib.sha256).digest()
b64 = lambda b: base64.b64encode(b).decode()
verificador = f"SCRAM-SHA-256${it}:{b64(sal)}${b64(hashlib.sha256(cliente).digest())}:{b64(servidor)}"
print(f"ALTER ROLE \"{papel}\" PASSWORD '{verificador}';")
PY
chmod 0600 "$CONF/desktop.env"
echo "ok: senha guardada em $CONF/desktop.env (root, 0600)"

passo "3. Gestão de homologação no mínimo, com o papel dos apps como dono"
sed -e "s/\"clinica-gestao\"/\"$GESTAO\"/g" -e "s/'clinica-gestao'/'$GESTAO'/g" "$REPO/deploy/gestao/papel-gestao.sql" \
  | sqlp -d "$BANCO" -v desktop="$ROLE" -f -
sed -e "s/\"clinica-gestao\"/\"$GESTAO\"/g" "$REPO/deploy/gestao/gestao-privilegio-minimo.sql" | sqlp -d "$BANCO" -f -

passo "4. Provas"
fora=$(sqlp -d "$PRODUCAO" -Atc "select count(*) from pg_tables where schemaname='public' and has_table_privilege('$ROLE', quote_ident(schemaname)||'.'||quote_ident(tablename), 'SELECT,INSERT,UPDATE,DELETE')")
[ "$fora" = "0" ] || { echo "PARE: o papel $ROLE tem acesso a $fora tabela(s) do banco da PRODUÇÃO" >&2; exit 1; }
echo "ok: $ROLE não lê nem grava nada do banco da produção"
dono=$(sqlp -d "$BANCO" -Atc "select pg_get_userbyid(relowner) from pg_class where oid='\"Configuracoes\"'::regclass")
[ "$dono" = "$ROLE" ] || { echo "PARE: Configuracoes é de $dono, não de $ROLE" >&2; exit 1; }
set -a; . "$CONF/desktop.env"; set +a
if PGPASSWORD="$CLINICA_DESKTOP_HML_SENHA" psql "host=127.0.0.1 port=$PORTA dbname=$BANCO user=$ROLE" -X -Atc 'select count(*) from "Configuracoes"' >/dev/null; then
  echo "ok: $ROLE entra no banco de homologação com a senha (127.0.0.1)"
else
  echo "PARE: $ROLE não entrou no banco de homologação por 127.0.0.1" >&2; exit 1
fi
unset CLINICA_DESKTOP_HML_SENHA
echo
echo "Pronto. Os apps entram com Host=127.0.0.1;Port=$PORTA;Database=$BANCO;Username=$ROLE e a senha de $CONF/desktop.env"
echo "(de fora da VPS, por um túnel SSH para 127.0.0.1:$PORTA)."

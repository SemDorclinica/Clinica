#!/usr/bin/env bash
# Prepara a GESTÃO WEB DE HOMOLOGAÇÃO (dez/2026, proposta de CI/homologação — passo 7; docs/homologacao.md).
# Rode como root, de dentro de um clone do repositório (os arquivos vêm do clone, não da main):
#   bash deploy/vps/instalar-gestao-hml.sh
# Pré-requisitos: a homologação do portal no ar com dados fictícios (passo 5: clinica-posto-hml) e a gestão
# de PRODUÇÃO já instalada (deploy/vps/instalar-gestao.sh: grupo do socket no túnel).
#
# O que faz (cada passo confere antes; pode rodar de novo, inclusive depois de recriar a homologação):
#   usuário clinica-gestao-hml; leitura do anel de chaves do PORTAL DE HOMOLOGAÇÃO; papel de banco
#   clinica-gestao-hml SÓ no banco de homologação (e prova que ele não lê nada do banco da produção);
#   /etc/clinica-gestao-hml/gestao.env; a unidade clinica-gestao-hml; o clinica-deploy com o alvo gestao-hml.
# NÃO toca: o banco da produção, os serviços da produção, o túnel (a rota é no painel da Cloudflare).
# O aplicativo chega pelo deploy (Run workflow, alvo "homologacao"), que instala o primeiro release.
set -euo pipefail
[ "$(id -u)" -eq 0 ] || { echo "rode como root (sudo -i)" >&2; exit 1; }
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
PORTA=45432
PRODUCAO=clinica
ROLE=clinica-gestao-hml
CHAVES=/var/lib/clinica-posto-hml/chaves
CONF=/etc/clinica-gestao-hml
passo() { echo; echo "== $*"; }
sqlp() { sudo -u postgres psql -p "$PORTA" -X -q -v ON_ERROR_STOP=1 "$@"; }

passo "Conferências"
for f in deploy/gestao/papel-gestao.sql deploy/gestao/gestao-privilegio-minimo.sql deploy/gestao/clinica-gestao-hml.service deploy/vps/clinica-deploy; do
  [ -f "$REPO/$f" ] || { echo "rode de dentro do clone do repositório: falta $f" >&2; exit 1; }
done
systemctl is-active --quiet clinica-posto-hml || { echo "o portal de homologação (clinica-posto-hml) não está rodando" >&2; exit 1; }
[ -d "$CHAVES" ] || { echo "anel de chaves do portal de homologação ausente: $CHAVES (abra o portal de homologação uma vez)" >&2; exit 1; }
getent group clinica-gestao-proxy >/dev/null || { echo "instale antes a gestão de produção (deploy/vps/instalar-gestao.sh): falta o grupo do socket no túnel" >&2; exit 1; }
command -v setfacl >/dev/null || { apt-get update -qq && apt-get install -y -qq acl; }
# O banco: SEMPRE o do portal de homologação, e só com o nome de homologação.
BANCO=$(grep -oE 'Database=clinica_posto_hml_[0-9]{8};' /etc/clinica-posto-hml/portal.env | sort -u)
[ "$(printf '%s\n' "$BANCO" | grep -c .)" -eq 1 ] || { echo "portal.env da homologação sem um Database=clinica_posto_hml_AAAAMMDD; único" >&2; exit 1; }
BANCO=${BANCO#Database=}; BANCO=${BANCO%;}
[ "$BANCO" != "$PRODUCAO" ] || exit 1
echo "banco de homologação: $BANCO"
sqlp -d "$BANCO" -Atc 'select 1' >/dev/null

passo "Usuário e grupos"
getent group clinica-posto-hml-chaves >/dev/null || groupadd --system clinica-posto-hml-chaves
id "$ROLE" >/dev/null 2>&1 || useradd --system --user-group --no-create-home --shell /usr/sbin/nologin "$ROLE"
usermod -a -G clinica-posto-hml-chaves "$ROLE"

passo "Leitura do anel de chaves do portal de HOMOLOGAÇÃO (ACL; o portal continua dono e único a escrever)"
# O systemd reaplica o modo da pasta de estado a cada partida do portal: 0710 deixa ATRAVESSAR, nunca listar.
install -d -m 0755 /etc/systemd/system/clinica-posto-hml.service.d
printf '[Service]\nStateDirectoryMode=0710\n' > /etc/systemd/system/clinica-posto-hml.service.d/gestao-chaves.conf
chmod 0710 /var/lib/clinica-posto-hml
setfacl -m g:clinica-posto-hml-chaves:x /var/lib/clinica-posto-hml
setfacl -m g:clinica-posto-hml-chaves:rx "$CHAVES"
setfacl -d -m g:clinica-posto-hml-chaves:r "$CHAVES"
find "$CHAVES" -maxdepth 1 -type f -name 'key-*.xml' -exec setfacl -m g:clinica-posto-hml-chaves:r {} +
chave=$(find "$CHAVES" -maxdepth 1 -name 'key-*.xml' | head -1)
if [ -z "$chave" ] || ! sudo -u "$ROLE" test -r "$chave"; then
  echo "a gestão de homologação ainda não lê as chaves do portal de homologação — pare aqui e mande esta saída" >&2; exit 1
fi
echo "ok: a gestão de homologação lê as chaves"

passo "Papel do banco: só DML, SÓ no banco de homologação"
dono=$(sqlp -d "$BANCO" -Atc "select tableowner from pg_tables where tablename='Evolucoes'")
[ -n "$dono" ] || { echo "tabela Evolucoes não encontrada em $BANCO" >&2; exit 1; }
# O MESMO papel-gestao.sql da produção, com o nome do papel trocado (só o identificador entre aspas).
sed -e "s/\"clinica-gestao\"/\"$ROLE\"/g" -e "s/'clinica-gestao'/'$ROLE'/g" "$REPO/deploy/gestao/papel-gestao.sql" \
  | sqlp -d "$BANCO" -v desktop="$dono" -f -
# E logo em seguida o MÍNIMO (X2-D1): sem ele, reinstalar devolveria o DELETE em toda tabela.
sed -e "s/\"clinica-gestao\"/\"$ROLE\"/g" "$REPO/deploy/gestao/gestao-privilegio-minimo.sql" | sqlp -d "$BANCO" -f -
sqlp -d "$BANCO" -c "GRANT CONNECT ON DATABASE \"$BANCO\" TO \"$ROLE\";"
# A PROVA de que ele não alcança a produção: nenhuma tabela do banco da clínica legível por este papel.
fora=$(sqlp -d "$PRODUCAO" -Atc "select count(*) from pg_tables where schemaname='public' and has_table_privilege('$ROLE', quote_ident(schemaname)||'.'||quote_ident(tablename), 'SELECT,INSERT,UPDATE,DELETE')")
[ "$fora" = "0" ] || { echo "PARE: o papel $ROLE tem acesso a $fora tabela(s) do banco da PRODUÇÃO" >&2; exit 1; }
echo "ok: $ROLE não lê nem grava nada do banco da produção"
if sudo -u "$ROLE" psql -h /var/run/postgresql -p "$PORTA" -d "$BANCO" -X -Atc 'select count(*) from "Usuarios"' >/dev/null 2>&1; then
  echo "ok: a gestão de homologação entra no banco de homologação (peer, sem senha)"
else
  hba=$(sqlp -Atc 'show hba_file')
  echo "a gestão de homologação não entrou no banco. Acrescente ANTES das outras linhas 'local' de $hba:" >&2
  echo "  local   $BANCO   $ROLE   peer" >&2
  echo "depois: systemctl reload postgresql   e rode este script de novo." >&2
  exit 1
fi

passo "Configuração e unidade"
install -d -m 0750 -o root -g "$ROLE" "$CONF"
# Homologação recriada (banco novo): o gestao.env do banco anterior é guardado com a data, não apagado.
if [ -f "$CONF/gestao.env" ] && ! grep -q "Database=$BANCO;" "$CONF/gestao.env"; then
  mv "$CONF/gestao.env" "$CONF/gestao.env.$(date +%Y%m%d%H%M%S)"
fi
if [ ! -f "$CONF/gestao.env" ]; then
  cat > "$CONF/gestao.env" <<ENV
ASPNETCORE_ENVIRONMENT=Production
TZ=America/Sao_Paulo
Gestao__Socket=/run/clinica-gestao-hml/gestao.sock
Gestao__Origem=https://homologacao.clinicasemdormacae.com.br
Gestao__DiretorioChaves=$CHAVES
ConnectionStrings__Clinica="Host=/var/run/postgresql;Port=$PORTA;Database=$BANCO;Username=$ROLE;Timeout=10;Maximum Pool Size=5;Include Error Detail=false"
ENV
fi
chown root:"$ROLE" "$CONF/gestao.env"; chmod 0640 "$CONF/gestao.env"
install -m 0644 "$REPO/deploy/gestao/clinica-gestao-hml.service" /etc/systemd/system/clinica-gestao-hml.service
install -d -m 0755 /opt/clinica-gestao-hml/releases
# O comando de deploy com o alvo gestao-hml (o sudoers não muda).
install -m 0755 -o root -g root "$REPO/deploy/vps/clinica-deploy" /usr/local/sbin/clinica-deploy
systemctl daemon-reload
# Já instalada antes (homologação recriada): reinicia para ler o banco novo. Primeira vez: o deploy sobe.
if [ -e /opt/clinica-gestao-hml/current ]; then systemctl restart clinica-gestao-hml; fi

echo
echo "Pronto. Falta (docs/homologacao.md, passo 7):"
echo " 1) Cloudflare: rota /gestao do endereço homologacao.clinicasemdormacae.com.br para"
echo "    unix:/run/clinica-gestao-hml/gestao.sock, ACIMA da rota do portal de homologação, e o Access."
echo " 2) GitHub: Run workflow \"Deploy do portal, da gestão e do site (VPS)\", alvo homologacao (instala o primeiro release)."

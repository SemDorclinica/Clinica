#!/usr/bin/env bash
# X2-D1 NA PRODUÇÃO — PREPARADO, NÃO RODADO (dez/2026). Só roda com o OK do dono para os GRANTs.
# Rode como root, de dentro de um clone do repositório, depois do OK:
#   bash deploy/gestao/producao-privilegio-minimo.sh --com-ok-do-dono
#
# O que faz no banco "clinica" (e em mais nada):
#   1. fotografa o que o papel "clinica-gestao" pode hoje e grava o DESFAZER em
#      /root/x2-gestao-desfazer-<data>.sql (GRANTs exatos do estado de antes);
#   2. roda o deploy/gestao/gestao-privilegio-minimo.sql — o MESMO que já roda na homologação;
#   3. mostra o antes e o depois (tabelas por combinação de privilégio).
# O X2-A1 não tem equivalente aqui: na produção os apps já entram como "clinica", o dono do banco.
# NÃO toca: pg_hba.conf, serviços, outros papéis, dados. Não reinicia nada.
# Desfazer:  sudo -u postgres psql -p 45432 -d clinica -v ON_ERROR_STOP=1 -f /root/x2-gestao-desfazer-<data>.sql
set -euo pipefail
[ "$(id -u)" -eq 0 ] || { echo "rode como root (sudo -i)" >&2; exit 1; }
[ "${1:-}" = "--com-ok-do-dono" ] || { echo "só com o OK do dono para os GRANTs: $0 --com-ok-do-dono" >&2; exit 2; }
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
PORTA=45432
BANCO=clinica
ROLE=clinica-gestao
SQL="$REPO/deploy/gestao/gestao-privilegio-minimo.sql"
[ -f "$SQL" ] || { echo "falta $SQL" >&2; exit 1; }
sqlp() { sudo -u postgres psql -p "$PORTA" -X -q -v ON_ERROR_STOP=1 -d "$BANCO" "$@"; }
resumo() {
  sqlp -Atc "select p, count(*) from (select c.relname, string_agg(v.l, '' order by v.o) p
    from pg_class c join pg_namespace n on n.oid = c.relnamespace
    cross join (values (1,'SELECT','S'),(2,'INSERT','I'),(3,'UPDATE','U'),(4,'DELETE','D')) v(o, priv, l)
    where n.nspname = 'public' and c.relkind = 'r' and has_table_privilege('$ROLE', c.oid, v.priv)
    group by 1) t group by 1 order by 1"
}
sqlp -Atc "select 1 from pg_roles where rolname='$ROLE'" | grep -q 1 || { echo "papel $ROLE não existe" >&2; exit 1; }

DESFAZER="/root/x2-gestao-desfazer-$(date +%Y%m%d%H%M%S).sql"
umask 077
sqlp -Atc "select format('GRANT %s ON public.%I TO %I;', string_agg(v.priv, ', ' order by v.o), c.relname, '$ROLE')
  from pg_class c join pg_namespace n on n.oid = c.relnamespace
  cross join (values (1,'SELECT'),(2,'INSERT'),(3,'UPDATE'),(4,'DELETE')) v(o, priv)
  where n.nspname = 'public' and c.relkind = 'r' and has_table_privilege('$ROLE', c.oid, v.priv)
  group by c.relname order by c.relname" > "$DESFAZER"
[ -s "$DESFAZER" ] || { echo "PARE: a fotografia do antes saiu vazia" >&2; exit 1; }
echo "desfazer gravado: $DESFAZER ($(wc -l < "$DESFAZER") tabelas)"

echo "== antes";  resumo
sqlp -f - < "$SQL"
echo "== depois"; resumo

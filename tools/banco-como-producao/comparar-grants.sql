-- Compara os privilégios do papel dos apps (:a) e do portal (:p) — só catálogo, só leitura.
-- Mesma consulta da conferência feita no banco de homologação em 11/12/2026 (Extra 2 da noite de HML).
-- Uso: psql -XAt -F $'\t' -d clinica -v a=clinica -v p=clinica-tablet -f comparar-grants.sql
-- Saída: TSV tipo/objeto/privilégios dos apps/privilégios do portal, os esquemas, os papéis e, no
-- fim, "risco_42501": tabela de que o papel dos apps NÃO é dono e onde falta TRIGGER ou REFERENCES —
-- migration com CREATE TRIGGER ou FOREIGN KEY para ela derruba a abertura do app.
with papeis(r) as (values (:'a'),(:'p')),
obj as (
  select 'tabela' tipo, format('%I.%I',n.nspname,c.relname) nome, c.oid, c.relkind from pg_class c join pg_namespace n on n.oid=c.relnamespace
   where c.relkind in ('r','p','v','m') and n.nspname not in ('pg_catalog','information_schema') and n.nspname !~ '^pg_toast'
  union all
  select 'sequencia', format('%I.%I',n.nspname,c.relname), c.oid, c.relkind from pg_class c join pg_namespace n on n.oid=c.relnamespace
   where c.relkind='S' and n.nspname not in ('pg_catalog','information_schema')),
priv as (
  select o.tipo,o.nome,pr.r,
   case when o.tipo='tabela' then concat_ws(',',
      case when has_table_privilege(pr.r,o.oid,'SELECT') then 'SELECT' end,
      case when has_table_privilege(pr.r,o.oid,'INSERT') then 'INSERT' end,
      case when has_table_privilege(pr.r,o.oid,'UPDATE') then 'UPDATE' end,
      case when has_table_privilege(pr.r,o.oid,'DELETE') then 'DELETE' end,
      case when has_table_privilege(pr.r,o.oid,'TRUNCATE') then 'TRUNCATE' end,
      case when has_table_privilege(pr.r,o.oid,'REFERENCES') then 'REFERENCES' end,
      case when has_table_privilege(pr.r,o.oid,'TRIGGER') then 'TRIGGER' end,
      case when pg_has_role(pr.r,(select relowner from pg_class where oid=o.oid),'USAGE') then 'DONO' end)
   else concat_ws(',',
      case when has_sequence_privilege(pr.r,o.oid,'USAGE') then 'USAGE' end,
      case when has_sequence_privilege(pr.r,o.oid,'SELECT') then 'SELECT' end,
      case when has_sequence_privilege(pr.r,o.oid,'UPDATE') then 'UPDATE' end) end p
  from obj o cross join papeis pr)
select a.tipo, a.nome, coalesce(nullif(a.p,''),'-') apps, coalesce(nullif(b.p,''),'-') portal
from priv a join priv b on a.tipo=b.tipo and a.nome=b.nome and b.r=:'p'
where a.r=:'a' order by 1,2;
\echo '# esquemas'
select nspname, has_schema_privilege(:'a',oid,'USAGE')||'/'||has_schema_privilege(:'a',oid,'CREATE'), has_schema_privilege(:'p',oid,'USAGE')||'/'||has_schema_privilege(:'p',oid,'CREATE') from pg_namespace where nspname not like 'pg\_%' and nspname<>'information_schema';
\echo '# papel'
select rolname, rolsuper, rolcreaterole, rolcreatedb, rolbypassrls, has_database_privilege(rolname,current_database(),'CONNECT'), has_database_privilege(rolname,current_database(),'CREATE') from pg_roles where rolname in (:'a',:'p');
\echo '# resumo'
with t as (select c.oid, format('%I.%I',n.nspname,c.relname) nome, c.relowner from pg_class c join pg_namespace n on n.oid=c.relnamespace where c.relkind in ('r','p') and n.nspname='public')
select 'risco_42501', nome, concat_ws(',', case when not has_table_privilege(:'a',oid,'TRIGGER') then 'sem TRIGGER' end, case when not has_table_privilege(:'a',oid,'REFERENCES') then 'sem REFERENCES' end, case when not has_table_privilege(:'a',oid,'DELETE') then 'sem DELETE' end)
from t where not pg_has_role(:'a',relowner,'USAGE') and (not has_table_privilege(:'a',oid,'TRIGGER') or not has_table_privilege(:'a',oid,'REFERENCES')) order by 2;

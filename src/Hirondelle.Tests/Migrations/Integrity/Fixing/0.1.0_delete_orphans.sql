delete from alias_usage where id_alias not in (select id from alias);

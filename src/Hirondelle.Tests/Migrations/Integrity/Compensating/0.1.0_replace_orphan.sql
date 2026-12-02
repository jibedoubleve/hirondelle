-- Fixes the orphan 37 but creates the orphan 99 on the same foreign key: the count does not change
delete from alias_usage where id_alias = 37;
insert into alias_usage (id_alias) values (99);

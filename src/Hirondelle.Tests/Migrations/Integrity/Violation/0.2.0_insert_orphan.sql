-- The usage 2 references an alias that does not exist: the whole script must be rolled back
insert into alias (id, name) values (1, 'home');
insert into alias_usage (id, id_alias) values (1, 1), (2, 37);

-- The first statement succeeds, the second one fails: the whole script must be rolled back
insert into users (name) values ('alice');
insert into table_that_does_not_exist (id) values (1);

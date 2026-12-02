-- Rebuilds the parent table (SQLite 12-step procedure).
-- With foreign keys on, 'drop table alias' would cascade-delete every usage.
create table alias_new (
    id          integer primary key,
    name        text not null,
    description text
);
insert into alias_new (id, name) select id, name from alias;
drop table alias;
alter table alias_new rename to alias;

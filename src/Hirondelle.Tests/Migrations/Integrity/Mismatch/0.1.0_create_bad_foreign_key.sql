-- 'parent.code' is neither a primary key nor unique: SQLite reports a foreign key mismatch
create table parent (code text);
create table child (code text references parent (code));
insert into parent (code) values ('a');
insert into child (code) values ('a');

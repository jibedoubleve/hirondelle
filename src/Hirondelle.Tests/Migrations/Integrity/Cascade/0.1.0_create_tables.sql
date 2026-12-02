create table alias (
    id   integer primary key,
    name text not null
);

create table alias_usage (
    id       integer primary key,
    id_alias integer not null references alias (id) on delete cascade
);

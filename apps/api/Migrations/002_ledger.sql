alter table stone_free.posted_transactions
    add column removed boolean not null default false;

create table stone_free.categories (
    workspace_id uuid not null references stone_free.workspaces (id),
    id text not null,
    label text not null,
    primary key (workspace_id, id)
);

insert into stone_free.categories (workspace_id, id, label)
select w.id, c.id, c.label
from stone_free.workspaces w
cross join (values ('groceries', 'Groceries'), ('dining', 'Dining'), ('bills', 'Bills'), ('transit', 'Transit')) c(id, label);

create table stone_free.transaction_annotations (
    workspace_id uuid not null,
    connection_id uuid not null,
    provider_id text not null,
    category_id text,
    reviewed boolean not null,
    primary key (workspace_id, connection_id, provider_id),
    foreign key (workspace_id, connection_id, provider_id)
        references stone_free.posted_transactions (workspace_id, connection_id, provider_id),
    foreign key (workspace_id, category_id) references stone_free.categories (workspace_id, id)
);

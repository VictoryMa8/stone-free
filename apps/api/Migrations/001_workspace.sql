create table stone_free.workspaces (
    id uuid primary key,
    owner_subject text not null unique
);

insert into stone_free.workspaces (id, owner_subject)
values ('8775eb19-17b9-4219-825a-294e6211d9a6', 'local-owner');

create table stone_free.connections (
    workspace_id uuid not null references stone_free.workspaces (id),
    id uuid not null,
    provider text not null check (provider in ('synthetic', 'sandbox')),
    item_id text not null,
    exchange_hash text not null,
    access_token_ciphertext bytea not null,
    cursor text not null default '',
    history_complete boolean not null default false,
    synced_at timestamptz,
    primary key (workspace_id, id),
    unique (workspace_id, provider),
    unique (workspace_id, provider, item_id),
    unique (workspace_id, provider, exchange_hash)
);

create table stone_free.accounts (
    workspace_id uuid not null,
    connection_id uuid not null,
    provider_id text not null,
    name text not null,
    mask text,
    account_type text not null,
    primary key (workspace_id, connection_id, provider_id),
    foreign key (workspace_id, connection_id) references stone_free.connections (workspace_id, id)
);

create table stone_free.posted_transactions (
    workspace_id uuid not null,
    connection_id uuid not null,
    provider_id text not null,
    account_id text not null,
    posted_on date not null,
    description text not null,
    amount numeric(19,2) not null,
    primary key (workspace_id, connection_id, provider_id),
    foreign key (workspace_id, connection_id, account_id)
        references stone_free.accounts (workspace_id, connection_id, provider_id)
);

create index posted_transactions_by_account
    on stone_free.posted_transactions (workspace_id, connection_id, account_id, posted_on);

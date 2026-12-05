-- Provider webhooks identify Items without a workspace ID.
create unique index sandbox_item_identity
    on stone_free.connections (item_id) where provider = 'sandbox';

alter table stone_free.connections add column webhook_url text;

alter table stone_free.posted_transactions
    add column pending boolean not null default false;

create table stone_free.sync_jobs (
    workspace_id uuid not null,
    connection_id uuid not null,
    requested bigint not null default 0,
    completed bigint not null default 0,
    available_at timestamptz not null default now(),
    claim_id uuid,
    failures integer not null default 0,
    reconnect_required boolean not null default false,
    authorization_version bigint not null default 0,
    primary key (workspace_id, connection_id),
    foreign key (workspace_id, connection_id) references stone_free.connections (workspace_id, id)
);

insert into stone_free.sync_jobs (workspace_id, connection_id)
select workspace_id, id from stone_free.connections;

create index sync_jobs_due on stone_free.sync_jobs (available_at)
    where requested > completed and not reconnect_required;

create table stone_free.webhook_receipts (
    provider text not null,
    fingerprint bytea not null,
    expires_at timestamptz not null,
    primary key (provider, fingerprint)
);

create index webhook_receipts_expiry on stone_free.webhook_receipts (provider, expires_at);

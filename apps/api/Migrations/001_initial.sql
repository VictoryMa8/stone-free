-- Every financial row belongs to a workspace. Each allowed person gets a private workspace on first sign-in.
create table stone_free.workspaces (
    id uuid primary key default gen_random_uuid(),
    created_at timestamptz not null default now()
);

create table stone_free.members (
    subject text primary key,
    email text not null,
    workspace_id uuid not null references stone_free.workspaces (id) on delete cascade,
    created_at timestamptz not null default now()
);

-- One Plaid Item per institution connection. A workspace can have many.
create table stone_free.items (
    id uuid primary key default gen_random_uuid(),
    workspace_id uuid not null references stone_free.workspaces (id) on delete cascade,
    plaid_item_id text not null unique,
    institution_id text,
    institution_name text not null,
    access_token bytea not null,
    cursor text,
    webhook_url text,
    status text not null default 'ok' check (status in ('ok', 'login_required', 'error')),
    error_code text,
    history_ready boolean not null default false,
    sync_requested_at timestamptz default now(),
    last_synced_at timestamptz,
    created_at timestamptz not null default now()
);

create index items_by_workspace on stone_free.items (workspace_id);

create table stone_free.accounts (
    id uuid primary key default gen_random_uuid(),
    workspace_id uuid not null references stone_free.workspaces (id) on delete cascade,
    item_id uuid not null references stone_free.items (id) on delete cascade,
    plaid_account_id text not null,
    name text not null,
    official_name text,
    mask text,
    type text not null,
    subtype text,
    current_balance numeric(19,2),
    available_balance numeric(19,2),
    credit_limit numeric(19,2),
    balance_currency text,
    balances_at timestamptz,
    unique (item_id, plaid_account_id)
);

create index accounts_by_workspace on stone_free.accounts (workspace_id);

-- kind decides how a category counts: expense toward spending, income and transfer never.
-- plaid_categories lists Plaid personal finance categories (primary or detailed) that map here
-- when the owner has not chosen a category. A detailed match wins over a primary match.
create table stone_free.categories (
    id uuid primary key default gen_random_uuid(),
    workspace_id uuid not null references stone_free.workspaces (id) on delete cascade,
    name text not null,
    color text not null,
    icon text not null,
    kind text not null check (kind in ('expense', 'income', 'transfer')),
    plaid_categories text[] not null default '{}',
    sort_order integer not null default 0,
    unique (workspace_id, name)
);

-- Provider columns are overwritten by sync. Owner columns (category_id, excluded, reviewed) never are.
-- amount follows Plaid: positive is money leaving the account, negative is money arriving.
create table stone_free.transactions (
    id uuid primary key default gen_random_uuid(),
    workspace_id uuid not null references stone_free.workspaces (id) on delete cascade,
    account_id uuid not null references stone_free.accounts (id) on delete cascade,
    plaid_transaction_id text not null,
    pending_transaction_id text,
    date date not null,
    authorized_date date,
    name text not null,
    merchant_name text,
    amount numeric(19,2) not null,
    pending boolean not null,
    plaid_category text,
    plaid_category_detailed text,
    category_id uuid references stone_free.categories (id) on delete set null,
    excluded boolean not null default false,
    reviewed boolean not null default false,
    unique (workspace_id, plaid_transaction_id)
);

create index transactions_by_workspace_date on stone_free.transactions (workspace_id, date desc);

-- The single place that decides a transaction's effective category. Budgets reuse it.
create view stone_free.ledger as
select t.*, coalesce(t.category_id, auto.id) as effective_category_id
from stone_free.transactions t
left join lateral (
    select c.id
    from stone_free.categories c
    where c.workspace_id = t.workspace_id
        and (t.plaid_category_detailed = any (c.plaid_categories) or t.plaid_category = any (c.plaid_categories))
    order by t.plaid_category_detailed = any (c.plaid_categories) desc, c.sort_order
    limit 1
) auto on true;

-- ASP.NET Core Data Protection keys, so sessions survive restarts and Cloud Run cold starts.
create table stone_free.data_protection_keys (
    name text primary key,
    xml text not null
);

-- Loyalty customer push notification subscriptions & store notifications
CREATE TABLE IF NOT EXISTS loyalty_push_subscriptions (
    id UUID PRIMARY KEY,
    tenant_id UUID NULL,
    customer_id UUID NULL,
    public_slug VARCHAR(80) NOT NULL,
    endpoint TEXT NOT NULL,
    p256dh TEXT NULL,
    auth TEXT NULL,
    user_agent VARCHAR(300) NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_loyalty_push_sub_slug_endpoint
    ON loyalty_push_subscriptions(public_slug, endpoint);

CREATE TABLE IF NOT EXISTS loyalty_notifications (
    id UUID PRIMARY KEY,
    tenant_id UUID NULL,
    customer_id UUID NULL,
    public_slug VARCHAR(80) NOT NULL,
    title VARCHAR(200) NOT NULL,
    body VARCHAR(1000) NOT NULL,
    is_read BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

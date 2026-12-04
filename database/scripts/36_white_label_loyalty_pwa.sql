-- White-label customer loyalty PWA branding settings
ALTER TABLE loyalty_settings
    ADD COLUMN IF NOT EXISTS public_slug VARCHAR(80),
    ADD COLUMN IF NOT EXISTS app_display_name VARCHAR(14),
    ADD COLUMN IF NOT EXISTS logo_url TEXT,
    ADD COLUMN IF NOT EXISTS brand_color_hex VARCHAR(16) NOT NULL DEFAULT '#2563EB',
    ADD COLUMN IF NOT EXISTS welcome_bonus_points INT NOT NULL DEFAULT 10;

CREATE UNIQUE INDEX IF NOT EXISTS uq_loyalty_settings_public_slug
    ON loyalty_settings(public_slug)
    WHERE public_slug IS NOT NULL;

-- CHỈ chạy trên Neon DEV. Không chạy nếu đã áp dụng EF migration tương ứng.
BEGIN;
ALTER TABLE "NhatKyTrucAIHub" ADD COLUMN IF NOT EXISTS "CheckInTuDong" boolean NOT NULL DEFAULT false;
ALTER TABLE "NhatKyTrucAIHub" ADD COLUMN IF NOT EXISTS "CheckOutTuDong" boolean NOT NULL DEFAULT false;
COMMIT;

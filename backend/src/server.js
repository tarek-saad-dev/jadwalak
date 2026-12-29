import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createApp } from './app.js';
import { DatabaseClient } from './db/client.js';
import { seedIfEmpty } from './db/seed.js';
import { startOutboxWorker } from './worker/outbox_worker.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PORT = Number(process.env.PORT || 8088);

async function main() {
  const db = new DatabaseClient({
    databaseUrl: process.env.DATABASE_URL,
    dataDir: path.resolve(__dirname, '../data/pgdata'),
  });
  await db.init();
  const seeded = await seedIfEmpty(db);
  startOutboxWorker(db, 5000);

  const app = createApp(db);
  app.listen(PORT, () => {
    console.log(
      `[Jadwalak Backend] Listening on http://localhost:${PORT}/v1 (DB mode: ${db.mode}, seeded: ${seeded})`,
    );
  });
}

main().catch((err) => {
  console.error('Failed to start Jadwalak backend:', err);
  process.exit(1);
});

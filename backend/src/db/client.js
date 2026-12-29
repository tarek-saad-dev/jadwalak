import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { PGlite } from '@electric-sql/pglite';
import pg from 'pg';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SCHEMA_PATH = path.resolve(__dirname, '../../sql/001_initial_schema.sql');

/**
 * Dual-mode PostgreSQL client:
 * - Uses standard `pg` Pool when DATABASE_URL is provided.
 * - Uses embedded real PostgreSQL (`@electric-sql/pglite`) locally when DATABASE_URL is unset.
 */
export class DatabaseClient {
  constructor({ databaseUrl, dataDir } = {}) {
    this.databaseUrl = databaseUrl || process.env.DATABASE_URL || null;
    this.dataDir = dataDir ?? null;
    this.mode = this.databaseUrl ? 'postgres' : 'pglite';
    this.pool = null;
    this.pglite = null;
  }

  async init() {
    if (this.mode === 'postgres') {
      this.pool = new pg.Pool({ connectionString: this.databaseUrl });
    } else {
      if (this.dataDir && this.dataDir !== 'memory://') {
        fs.mkdirSync(this.dataDir, { recursive: true });
        this.pglite = new PGlite(this.dataDir);
      } else {
        this.pglite = new PGlite();
      }
      await this.pglite.waitReady;
    }

    const schemaSql = fs.readFileSync(SCHEMA_PATH, 'utf8');
    await this.exec(schemaSql);
  }

  async exec(sql) {
    if (this.mode === 'postgres') {
      await this.pool.query(sql);
    } else {
      await this.pglite.exec(sql);
    }
  }

  async query(sql, params = []) {
    if (this.mode === 'postgres') {
      return this.pool.query(sql, params);
    }
    return this.pglite.query(sql, params);
  }

  /**
   * Executes [fn] inside an ACID PostgreSQL transaction (BEGIN / COMMIT / ROLLBACK).
   */
  async transaction(fn) {
    if (this.mode === 'postgres') {
      const client = await this.pool.connect();
      try {
        await client.query('BEGIN');
        const result = await fn({
          query: (sql, params = []) => client.query(sql, params),
        });
        await client.query('COMMIT');
        return result;
      } catch (err) {
        await client.query('ROLLBACK');
        throw err;
      } finally {
        client.release();
      }
    }

    return this.pglite.transaction(async (tx) =>
      fn({
        query: (sql, params = []) => tx.query(sql, params),
      }),
    );
  }

  async close() {
    if (this.pool) await this.pool.end();
    if (this.pglite) await this.pglite.close();
  }
}

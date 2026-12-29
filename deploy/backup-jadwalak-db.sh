#!/usr/bin/env bash
set -euo pipefail

BACKUP_DIR="/var/backups/jadwalak"
TIMESTAMP="$(date +%Y%m%d_%H%M%S)"
OUT_FILE="${BACKUP_DIR}/jadwalak_prod_${TIMESTAMP}.sql.gz"

mkdir -p "${BACKUP_DIR}"
chmod 700 "${BACKUP_DIR}"

# Requires /etc/jadwalak/api.env or postgres peer auth
sudo -u postgres pg_dump --format=plain --no-owner --no-privileges jadwalak_prod | gzip -9 > "${OUT_FILE}"
chmod 600 "${OUT_FILE}"

# Keep last 14 days of backups
find "${BACKUP_DIR}" -type f -name "jadwalak_prod_*.sql.gz" -mtime +14 -delete
echo "Backup saved: ${OUT_FILE}"

'use client';

import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Typography from '@mui/material/Typography';
import type { AuditEntryDto } from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

/** Tradução com volta ao texto original quando a chave não existe (ação nova antes da tradução). */
function label(key: string, fallback: string): string {
  const text = t(key as MessageKey);
  return text === key ? fallback : text;
}

function describe(entry: AuditEntryDto): string {
  const before = (entry.before ?? {}) as Record<string, string | null>;
  const after = (entry.after ?? {}) as Record<string, string | null>;
  const keys = [...new Set([...Object.keys(before), ...Object.keys(after)])];
  return keys
    .map((key) => {
      const name = label(`audit.fields.${key}`, key);
      const was = before[key];
      const now = after[key];
      if (key in before && key in after) return `${name}: ${was ?? '—'} → ${now ?? '—'}`;
      if (key in before) return `${name} (${t('audit.before')}): ${was ?? '—'}`;
      return `${name}: ${now ?? '—'}`;
    })
    .join(' · ');
}

/** Trilha de auditoria (SPEC-AUD-001): quem, quando, o quê, valor anterior e novo. */
export function AuditTrailList({ entries }: { entries: AuditEntryDto[] }) {
  if (entries.length === 0) return <Typography color="text.secondary">{t('audit.empty')}</Typography>;
  return (
    <List disablePadding>
      {entries.map((entry) => {
        const details = describe(entry);
        return (
          <ListItem key={entry.id} divider alignItems="flex-start">
            <ListItemText
              primary={label(`audit.actions.${entry.action}`, entry.action)}
              secondary={
                <>
                  {details && (
                    <Typography component="span" variant="body2" display="block" color="text.primary">
                      {details}
                    </Typography>
                  )}
                  {`${entry.actorName ?? (entry.actorId ? '—' : t('audit.system'))} · ${new Date(entry.occurredAt).toLocaleString('pt-BR')}`}
                </>
              }
            />
          </ListItem>
        );
      })}
    </List>
  );
}

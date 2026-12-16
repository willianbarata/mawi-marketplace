'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getListAccountSanctionsQueryKey,
  getListModerationAppealsQueryKey,
  getListModerationCasesQueryKey,
  getListProhibitedTermsQueryKey,
  useApplyAccountSanction,
  useCreateProhibitedTerm,
  useDeactivateProhibitedTerm,
  useDecideModerationAppeal,
  useDecideModerationCase,
  useListAccountSanctions,
  useListModerationAppeals,
  useListModerationCases,
  useListProhibitedTerms,
  type AppealDto,
  type ModerationCaseDto,
  type ProhibitedTermDto,
  type SanctionDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

function errMsg(err: unknown): string {
  if (err instanceof ApiError) return err.message;
  return err instanceof Error ? err.message : String(err);
}

/** Backoffice: fila humana com SLA, recursos, lista versionada de proibidos e sanções (SPEC-TNS-001 / F4-WEB-02). */
export function TrustAdmin() {
  const queryClient = useQueryClient();

  const casesQuery = useListModerationCases({ status: 'open' }, { query: { retry: false } });
  const appealsQuery = useListModerationAppeals({ status: 'open' }, { query: { retry: false } });
  const termsQuery = useListProhibitedTerms({ activeOnly: false }, { query: { retry: false } });
  const sanctionsQuery = useListAccountSanctions(undefined, { query: { retry: false } });

  const decideCaseMut = useDecideModerationCase();
  const decideAppealMut = useDecideModerationAppeal();
  const createTermMut = useCreateProhibitedTerm();
  const deactivateTermMut = useDeactivateProhibitedTerm();
  const applySanctionMut = useApplyAccountSanction();

  const [caseReasons, setCaseReasons] = useState<Record<string, string>>({});
  const [appealNotes, setAppealNotes] = useState<Record<string, string>>({});
  const [term, setTerm] = useState('');
  const [termGroup, setTermGroup] = useState('geral');
  const [termSeverity, setTermSeverity] = useState<'block' | 'review'>('block');
  const [termReason, setTermReason] = useState('');
  const [sanctionAccountId, setSanctionAccountId] = useState('');
  const [sanctionKind, setSanctionKind] = useState<'warning' | 'listing_limit' | 'suspension' | 'ban'>('warning');
  const [sanctionReason, setSanctionReason] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (casesQuery.error instanceof ApiError && casesQuery.error.status === 403) {
    return <Alert severity="warning">{t('trust.admin.noAccess')}</Alert>;
  }

  const cases = casesQuery.data?.status === 200 ? (casesQuery.data.data as ModerationCaseDto[]) : [];
  const appeals = appealsQuery.data?.status === 200 ? (appealsQuery.data.data as AppealDto[]) : [];
  const terms = termsQuery.data?.status === 200 ? (termsQuery.data.data as ProhibitedTermDto[]) : [];
  const sanctions = sanctionsQuery.data?.status === 200 ? (sanctionsQuery.data.data as SanctionDto[]) : [];

  const refreshAll = () => {
    void queryClient.invalidateQueries({ queryKey: getListModerationCasesQueryKey({ status: 'open' }) });
    void queryClient.invalidateQueries({ queryKey: getListModerationAppealsQueryKey({ status: 'open' }) });
    void queryClient.invalidateQueries({ queryKey: getListProhibitedTermsQueryKey({ activeOnly: false }) });
    void queryClient.invalidateQueries({ queryKey: getListAccountSanctionsQueryKey() });
  };

  const run = async (fn: () => Promise<unknown>) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      setNotice(t('trust.admin.actionSuccess'));
      refreshAll();
    } catch (err) {
      setError(errMsg(err));
    }
  };

  return (
    <Stack spacing={3} data-testid="trust-admin">
      <Typography variant="h5" fontWeight={800}>
        {t('trust.admin.title')}
      </Typography>

      {error && <Alert severity="error">{error}</Alert>}
      {notice && <Alert severity="success">{notice}</Alert>}

      {/* 1. Fila humana de moderação e denúncias (SLA) */}
      <Card variant="outlined">
        <CardContent>
          <Stack spacing={2}>
            <Typography variant="h6" fontWeight={700}>
              {t('trust.admin.casesTitle')}
            </Typography>
            {cases.length === 0 ? (
              <Typography color="text.secondary">{t('trust.admin.casesEmpty')}</Typography>
            ) : (
              <Stack spacing={2}>
                {cases.map((c) => (
                  <Card key={c.id} variant="outlined" data-testid="moderation-case-card">
                    <CardContent>
                      <Stack spacing={1.25}>
                        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                          <Chip size="small" color={c.priority === 'high' ? 'error' : 'default'} label={c.ruleCode} />
                          <Chip
                            size="small"
                            color={c.slaBreached ? 'error' : 'info'}
                            label={
                              c.slaBreached
                                ? t('trust.admin.slaBreached')
                                : t('trust.admin.slaOk', { date: new Date(c.slaDueAt).toLocaleString('pt-BR') })
                            }
                          />
                          {c.reportCount > 0 && (
                            <Chip size="small" color="warning" label={t('trust.admin.reportsCount', { count: c.reportCount })} />
                          )}
                        </Stack>
                        <Typography variant="subtitle1" fontWeight={700}>
                          {c.summary}
                        </Typography>
                        <Typography variant="caption" color="text.secondary" sx={{ fontFamily: 'monospace' }}>
                          {c.evidenceJson}
                        </Typography>
                        <TextField
                          size="small"
                          label={t('trust.admin.decisionReason')}
                          value={caseReasons[c.id] ?? ''}
                          onChange={(e) => setCaseReasons((prev) => ({ ...prev, [c.id]: e.target.value }))}
                          inputProps={{ 'data-testid': `case-reason-${c.id}` }}
                        />
                        <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                          <Button
                            size="small"
                            variant="contained"
                            color="success"
                            onClick={() =>
                              void run(() =>
                                decideCaseMut.mutateAsync({
                                  id: c.id,
                                  data: { action: 'approve', reason: caseReasons[c.id] || 'Revisado e aprovado.' },
                                }),
                              )
                            }
                            data-testid="case-approve-btn"
                          >
                            {t('trust.admin.approve')}
                          </Button>
                          <Button
                            size="small"
                            variant="outlined"
                            color="warning"
                            onClick={() =>
                              void run(() =>
                                decideCaseMut.mutateAsync({
                                  id: c.id,
                                  data: { action: 'reject', reason: caseReasons[c.id] || 'Recusado na revisão humana.' },
                                }),
                              )
                            }
                            data-testid="case-reject-btn"
                          >
                            {t('trust.admin.reject')}
                          </Button>
                          <Button
                            size="small"
                            variant="outlined"
                            color="error"
                            onClick={() =>
                              void run(() =>
                                decideCaseMut.mutateAsync({
                                  id: c.id,
                                  data: { action: 'ban_owner', reason: caseReasons[c.id] || 'Violação grave das regras.' },
                                }),
                              )
                            }
                            data-testid="case-ban-btn"
                          >
                            {t('trust.admin.banOwner')}
                          </Button>
                        </Stack>
                      </Stack>
                    </CardContent>
                  </Card>
                ))}
              </Stack>
            )}
          </Stack>
        </CardContent>
      </Card>

      {/* 2. Recursos de anunciantes */}
      <Card variant="outlined">
        <CardContent>
          <Stack spacing={2}>
            <Typography variant="h6" fontWeight={700}>
              {t('trust.admin.appealsTitle')}
            </Typography>
            {appeals.length === 0 ? (
              <Typography color="text.secondary">{t('trust.admin.appealsEmpty')}</Typography>
            ) : (
              <Stack spacing={2}>
                {appeals.map((a) => (
                  <Card key={a.id} variant="outlined" data-testid="moderation-appeal-card">
                    <CardContent>
                      <Stack spacing={1.25}>
                        <Typography variant="subtitle2" color="text.secondary">
                          {`${a.targetType} · ${a.targetId}`}
                        </Typography>
                        <Typography variant="body1">{a.justification}</Typography>
                        <TextField
                          size="small"
                          label={t('trust.admin.appealNote')}
                          value={appealNotes[a.id] ?? ''}
                          onChange={(e) => setAppealNotes((prev) => ({ ...prev, [a.id]: e.target.value }))}
                          inputProps={{ 'data-testid': 'appeal-decision-note' }}
                        />
                        <Stack direction="row" spacing={1}>
                          <Button
                            size="small"
                            variant="contained"
                            color="success"
                            onClick={() =>
                              void run(() =>
                                decideAppealMut.mutateAsync({
                                  id: a.id,
                                  data: { approve: true, note: appealNotes[a.id] || 'Recurso procedente; anúncio liberado.' },
                                }),
                              )
                            }
                            data-testid="appeal-approve-btn"
                          >
                            {t('trust.admin.approveAppeal')}
                          </Button>
                          <Button
                            size="small"
                            variant="outlined"
                            color="error"
                            onClick={() =>
                              void run(() =>
                                decideAppealMut.mutateAsync({
                                  id: a.id,
                                  data: { approve: false, note: appealNotes[a.id] || 'Decisão mantida após revisão.' },
                                }),
                              )
                            }
                            data-testid="appeal-reject-btn"
                          >
                            {t('trust.admin.rejectAppeal')}
                          </Button>
                        </Stack>
                      </Stack>
                    </CardContent>
                  </Card>
                ))}
              </Stack>
            )}
          </Stack>
        </CardContent>
      </Card>

      {/* 3. Lista versionada de termos proibidos (RN-TNS-02) */}
      <Card variant="outlined">
        <CardContent>
          <Stack spacing={2}>
            <Typography variant="h6" fontWeight={700}>
              {t('trust.admin.termsTitle')}
            </Typography>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                size="small"
                label={t('trust.admin.termLabel')}
                value={term}
                onChange={(e) => setTerm(e.target.value)}
                fullWidth
                inputProps={{ 'data-testid': 'prohibited-term-input' }}
              />
              <TextField
                size="small"
                label={t('trust.admin.termGroup')}
                value={termGroup}
                onChange={(e) => setTermGroup(e.target.value)}
                sx={{ minWidth: 160 }}
              />
              <TextField
                select
                size="small"
                label={t('trust.admin.termSeverity')}
                value={termSeverity}
                onChange={(e) => setTermSeverity(e.target.value as 'block' | 'review')}
                sx={{ minWidth: 200 }}
              >
                <MenuItem value="block">{t('trust.admin.severityBlock')}</MenuItem>
                <MenuItem value="review">{t('trust.admin.severityReview')}</MenuItem>
              </TextField>
            </Stack>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                size="small"
                label={t('trust.admin.termReason')}
                value={termReason}
                onChange={(e) => setTermReason(e.target.value)}
                fullWidth
              />
              <Button
                variant="contained"
                onClick={() =>
                  void run(async () => {
                    await createTermMut.mutateAsync({
                      data: {
                        term,
                        categoryGroup: termGroup,
                        severity: termSeverity,
                        reasonMessage: termReason || `Anúncio bloqueado por conter '${term}'.`,
                      },
                    });
                    setTerm('');
                    setTermReason('');
                  })
                }
                disabled={!term.trim()}
                data-testid="prohibited-term-add-btn"
              >
                {t('trust.admin.addTermBtn')}
              </Button>
            </Stack>
            <Divider />
            <Stack spacing={1}>
              {terms.map((item) => (
                <Stack
                  key={item.id}
                  direction="row"
                  justifyContent="space-between"
                  alignItems="center"
                  spacing={1}
                  sx={{ py: 0.5 }}
                >
                  <Box>
                    <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                      <Typography fontWeight={700}>{item.term}</Typography>
                      <Chip size="small" label={item.categoryGroup} variant="outlined" />
                      <Chip size="small" label={t('trust.admin.versionBadge', { version: item.version })} />
                      <Chip
                        size="small"
                        color={item.active ? 'success' : 'default'}
                        label={item.active ? t('trust.admin.activeBadge') : t('trust.admin.inactiveBadge')}
                      />
                    </Stack>
                    <Typography variant="caption" color="text.secondary">
                      {item.reasonMessage}
                    </Typography>
                  </Box>
                  {item.active && (
                    <Button
                      size="small"
                      color="error"
                      onClick={() => void run(() => deactivateTermMut.mutateAsync({ id: item.id }))}
                    >
                      {t('trust.admin.deactivateTerm')}
                    </Button>
                  )}
                </Stack>
              ))}
            </Stack>
          </Stack>
        </CardContent>
      </Card>

      {/* 4. Sanções graduais (RN-TNS-06) */}
      <Card variant="outlined">
        <CardContent>
          <Stack spacing={2}>
            <Typography variant="h6" fontWeight={700}>
              {t('trust.admin.sanctionsTitle')}
            </Typography>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                size="small"
                label={t('trust.admin.accountId')}
                value={sanctionAccountId}
                onChange={(e) => setSanctionAccountId(e.target.value)}
                fullWidth
              />
              <TextField
                select
                size="small"
                label={t('trust.admin.sanctionKind')}
                value={sanctionKind}
                onChange={(e) => setSanctionKind(e.target.value as typeof sanctionKind)}
                sx={{ minWidth: 220 }}
              >
                {(['warning', 'listing_limit', 'suspension', 'ban'] as const).map((k) => (
                  <MenuItem key={k} value={k}>
                    {t(`trust.admin.sanctionKinds.${k}` as MessageKey)}
                  </MenuItem>
                ))}
              </TextField>
            </Stack>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField
                size="small"
                label={t('trust.admin.sanctionReason')}
                value={sanctionReason}
                onChange={(e) => setSanctionReason(e.target.value)}
                fullWidth
              />
              <Button
                variant="outlined"
                color="error"
                disabled={!sanctionAccountId.trim() || !sanctionReason.trim()}
                onClick={() =>
                  void run(async () => {
                    await applySanctionMut.mutateAsync({
                      data: { accountId: sanctionAccountId.trim(), kind: sanctionKind, reason: sanctionReason.trim(), durationDays: null },
                    });
                    setSanctionAccountId('');
                    setSanctionReason('');
                  })
                }
              >
                {t('trust.admin.applySanctionBtn')}
              </Button>
            </Stack>
            {sanctions.length === 0 ? (
              <Typography color="text.secondary">{t('trust.admin.sanctionsEmpty')}</Typography>
            ) : (
              <Stack spacing={1}>
                {sanctions.map((s) => (
                  <Typography key={s.id} variant="body2">
                    {`${s.kind} · ${s.accountId} — ${s.reason}`}
                  </Typography>
                ))}
              </Stack>
            )}
          </Stack>
        </CardContent>
      </Card>
    </Stack>
  );
}

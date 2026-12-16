'use client';

import { useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import FormControlLabel from '@mui/material/FormControlLabel';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  createPartnerApplication,
  getListAdminPartnerWebhooksQueryKey,
  getListPartnerApplicationsQueryKey,
  processPartnerWebhooks,
  rotatePartnerClientSecret,
  rotatePartnerWebhookSecret,
  updatePartnerApplication,
  useListAdminPartnerWebhooks,
  useListPartnerApplications,
  type PartnerAppCreatedDto,
  type PartnerAppDto,
  type WebhookDeliveryDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

const ALL_SCOPES = [
  'catalog:read',
  'catalog:write',
  'stock:write',
  'orders:read',
  'orders:write',
  'store:write',
  'finance:read',
] as const;

const k = (key: string) => key as MessageKey;

function messageOf(error: unknown): string {
  return error instanceof ApiError ? (error.problem.detail ?? error.message) : t('common.error');
}

export function PartnersAdmin() {
  const queryClient = useQueryClient();
  const appsQuery = useListPartnerApplications();
  const webhooksQuery = useListAdminPartnerWebhooks({ take: 30 });

  const [name, setName] = useState('');
  const [slug, setSlug] = useState('');
  const [description, setDescription] = useState('');
  const [redirectUris, setRedirectUris] = useState('http://localhost:4999/oauth/callback');
  const [webhookUrl, setWebhookUrl] = useState('');
  const [scopes, setScopes] = useState<string[]>([...ALL_SCOPES]);
  const [busy, setBusy] = useState(false);
  const [created, setCreated] = useState<PartnerAppCreatedDto>();
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();

  const forbidden = appsQuery.error instanceof ApiError && appsQuery.error.status === 403;
  if (forbidden) {
    return <Alert severity="warning">{t('partners.admin.noAccess')}</Alert>;
  }

  const apps = (appsQuery.data?.data as PartnerAppDto[] | undefined) ?? [];
  const deliveries = (webhooksQuery.data?.data as WebhookDeliveryDto[] | undefined) ?? [];

  async function refresh() {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: getListPartnerApplicationsQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getListAdminPartnerWebhooksQueryKey({ take: 30 }) }),
    ]);
  }

  function toggleScope(scope: string) {
    setScopes((prev) => (prev.includes(scope) ? prev.filter((s) => s !== scope) : [...prev, scope]));
  }

  async function submitCreate(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(undefined);
    setNotice(undefined);
    setCreated(undefined);
    try {
      const uris = redirectUris
        .split('\n')
        .map((u) => u.trim())
        .filter(Boolean);
      const res = await createPartnerApplication({
        name: name.trim(),
        slug: slug.trim(),
        description: description.trim() || null,
        redirectUris: uris,
        allowedScopes: scopes,
        webhookUrl: webhookUrl.trim() || null,
      });
      if (res.status === 201) {
        setCreated(res.data);
        setName('');
        setSlug('');
        setDescription('');
        await refresh();
      }
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function toggleActive(app: PartnerAppDto) {
    setBusy(true);
    setError(undefined);
    try {
      await updatePartnerApplication(app.id, {
        name: app.name,
        description: app.description ?? null,
        redirectUris: app.redirectUris,
        allowedScopes: app.allowedScopes,
        webhookUrl: app.webhookUrl ?? null,
        active: !app.active,
      });
      await refresh();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function handleRotateSecret(appId: string) {
    setBusy(true);
    setError(undefined);
    try {
      const res = await rotatePartnerClientSecret(appId);
      if (res.status === 200) {
        setNotice(t('partners.admin.rotatedNotice', { value: res.data.clientSecret }));
      }
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function handleRotateWebhook(appId: string) {
    setBusy(true);
    setError(undefined);
    try {
      const res = await rotatePartnerWebhookSecret(appId);
      if (res.status === 200) {
        setNotice(t('partners.admin.rotatedNotice', { value: res.data.webhookSecret }));
      }
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function handleProcessWebhooks() {
    setBusy(true);
    setError(undefined);
    try {
      const res = await processPartnerWebhooks();
      if (res.status === 200) {
        setNotice(t('partners.admin.processedNotice', { delivered: res.data.delivered, failed: res.data.failed }));
        await refresh();
      }
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={2.5}>
      <Card variant="outlined">
        <CardContent>
          <Typography variant="h6" fontWeight={700} gutterBottom>
            {t('partners.admin.newApp')}
          </Typography>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
            {t('partners.admin.help')}
          </Typography>
          <Stack component="form" onSubmit={submitCreate} spacing={1.5}>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
              <TextField label={t('partners.admin.name')} value={name} onChange={(e) => setName(e.target.value)} required fullWidth size="small" />
              <TextField label={t('partners.admin.slug')} value={slug} onChange={(e) => setSlug(e.target.value)} required fullWidth size="small" />
            </Stack>
            <TextField label={t('partners.admin.description')} value={description} onChange={(e) => setDescription(e.target.value)} fullWidth size="small" />
            <TextField
              label={t('partners.admin.redirectUris')}
              value={redirectUris}
              onChange={(e) => setRedirectUris(e.target.value)}
              multiline
              minRows={2}
              required
              fullWidth
              size="small"
            />
            <TextField label={t('partners.admin.webhookUrl')} value={webhookUrl} onChange={(e) => setWebhookUrl(e.target.value)} fullWidth size="small" />
            <Box>
              <Typography variant="caption" color="text.secondary" display="block">
                {t('partners.admin.allowedScopes')}
              </Typography>
              <Stack direction="row" flexWrap="wrap" useFlexGap spacing={0.5}>
                {ALL_SCOPES.map((scope) => (
                  <FormControlLabel
                    key={scope}
                    control={<Checkbox size="small" checked={scopes.includes(scope)} onChange={() => toggleScope(scope)} />}
                    label={scope}
                  />
                ))}
              </Stack>
            </Box>
            <Button type="submit" variant="contained" disabled={busy || !name.trim() || !slug.trim() || scopes.length === 0}>
              {t('partners.admin.createBtn')}
            </Button>
          </Stack>
          {created && (
            <Alert severity="warning" sx={{ mt: 2 }} data-testid="partner-created-secrets">
              <Typography variant="subtitle2" fontWeight={700}>
                {t('partners.admin.createdWarning')}
              </Typography>
              <Typography variant="body2" sx={{ wordBreak: 'break-all' }}>
                {t('partners.admin.clientId')}: <code>{created.application.clientId}</code>
              </Typography>
              <Typography variant="body2" sx={{ wordBreak: 'break-all' }}>
                {t('partners.admin.clientSecret')}: <code>{created.clientSecret}</code>
              </Typography>
              <Typography variant="body2" sx={{ wordBreak: 'break-all' }}>
                {t('partners.admin.webhookSecret')}: <code>{created.webhookSecret}</code>
              </Typography>
            </Alert>
          )}
          {notice && (
            <Alert severity="info" sx={{ mt: 1.5, wordBreak: 'break-all' }}>
              {notice}
            </Alert>
          )}
          {error && (
            <Alert severity="error" sx={{ mt: 1.5 }}>
              {error}
            </Alert>
          )}
        </CardContent>
      </Card>

      <Card variant="outlined">
        <CardContent>
          <Typography variant="h6" fontWeight={700} gutterBottom>
            {t('partners.admin.title')}
          </Typography>
          {apps.length === 0 ? (
            <Typography color="text.secondary">{t('partners.admin.empty')}</Typography>
          ) : (
            <Stack spacing={1.5}>
              {apps.map((app) => (
                <Card key={app.id} variant="outlined" data-testid="partner-app-row">
                  <CardContent>
                    <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1} flexWrap="wrap" useFlexGap>
                      <Box>
                        <Typography fontWeight={700}>
                          {app.name} ({app.slug})
                        </Typography>
                        <Typography variant="caption" color="text.secondary" display="block">
                          {t('partners.admin.clientId')}: {app.clientId}
                        </Typography>
                        {app.webhookUrl && (
                          <Typography variant="caption" color="text.secondary" display="block">
                            Webhook: {app.webhookUrl}
                          </Typography>
                        )}
                      </Box>
                      <Chip
                        size="small"
                        color={app.active ? 'success' : 'default'}
                        label={app.active ? t('partners.admin.active') : t('partners.admin.inactive')}
                      />
                    </Stack>
                    <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap sx={{ my: 1 }}>
                      {app.allowedScopes.map((s) => (
                        <Chip key={s} size="small" variant="outlined" label={t(k(`partners.scopes.${s}`))} />
                      ))}
                    </Stack>
                    <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                      <Button size="small" variant="outlined" disabled={busy} onClick={() => void toggleActive(app)}>
                        {app.active ? t('partners.admin.suspend') : t('partners.admin.activate')}
                      </Button>
                      <Button size="small" variant="outlined" disabled={busy} onClick={() => void handleRotateSecret(app.id)}>
                        {t('partners.admin.rotateSecret')}
                      </Button>
                      <Button size="small" variant="outlined" disabled={busy} onClick={() => void handleRotateWebhook(app.id)}>
                        {t('partners.admin.rotateWebhookSecret')}
                      </Button>
                    </Stack>
                  </CardContent>
                </Card>
              ))}
            </Stack>
          )}
        </CardContent>
      </Card>

      <Card variant="outlined">
        <CardContent>
          <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 1.5 }}>
            <Typography variant="h6" fontWeight={700}>
              {t('partners.admin.webhooksTitle')}
            </Typography>
            <Button size="small" variant="outlined" disabled={busy} onClick={() => void handleProcessWebhooks()}>
              {t('partners.admin.processWebhooks')}
            </Button>
          </Stack>
          {deliveries.length === 0 ? (
            <Typography color="text.secondary">{t('partners.portal.webhooksEmpty')}</Typography>
          ) : (
            <Stack spacing={1}>
              {deliveries.map((d) => (
                <Stack key={d.id} direction="row" justifyContent="space-between" alignItems="center" spacing={1}>
                  <Typography variant="body2">
                    {d.applicationName} ·{' '}
                    {t('partners.portal.deliveryMeta', {
                      event: d.eventType,
                      status: d.status,
                      http: d.lastHttpStatus ?? '—',
                      attempts: d.attemptCount,
                      max: d.maxAttempts,
                    })}
                  </Typography>
                  <Chip
                    size="small"
                    color={d.status === 'delivered' ? 'success' : d.status === 'failed' ? 'error' : 'warning'}
                    label={d.status}
                  />
                </Stack>
              ))}
            </Stack>
          )}
        </CardContent>
      </Card>
    </Stack>
  );
}

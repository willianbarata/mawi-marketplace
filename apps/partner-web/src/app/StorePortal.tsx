'use client';

import { useEffect, useRef, useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl, openBlob, type AuthSession } from '@mawi-market/api-client';
import {
  acceptInvitation,
  addSellerLicense,
  getSellerLicenseDocument,
  uploadSellerLicenseDocument,
  createSeller,
  getGetSellerProfileQueryKey,
  getListMyInvitationsQueryKey,
  getListMySellersQueryKey,
  getListSellerInvitationsQueryKey,
  getListSellerLicensesQueryKey,
  getListSellerMembersQueryKey,
  inviteSellerMember,
  removeSellerMember,
  revokeSellerInvitation,
  setSellerPayout,
  submitSeller,
  updateSellerProfile,
  useGetSellerProfile,
  useListMyInvitations,
  useListMySellers,
  useListSellerInvitations,
  useListSellerLicenses,
  useListSellerMembers,
  useListSellerAuditTrail,
} from '@mawi-market/api-client/generated';
import type { MySellerDto, PagedResultOfAuditEntryDto, SellerProfileDto } from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { AuditTrailList } from '@mawi-market/ui';
import { DeliveryZonesTab } from './DeliveryZones';
import { FinanceTab } from './FinanceTab';
import { IntegrationsTab } from './IntegrationsTab';
import { MenuEditor } from './MenuEditor';
import { HoursTab, OrdersTab } from './OrdersTab';
import { ProductsTab } from './ProductsTab';
import { ReturnsTab } from './ReturnsTab';
import { ReviewsTab } from './ReviewsTab';
import { StoreBranding } from './StoreBranding';
import { SupportTab } from './SupportTab';

/** Loja em nome de quem o portal age (cabeçalho X-Seller-Id). Lido pelo cliente HTTP a cada requisição. */
let currentSellerId: string | undefined;
export const phoneSellerId = () => currentSellerId;
export const setCurrentSellerId = (id: string | undefined) => {
  currentSellerId = id;
};

const roles = ['manager', 'attendant', 'kitchen', 'finance', 'courier'] as const;
const licenseTypes = ['anp_glp_reseller', 'operating_permit', 'sanitary_license', 'afe', 'crf'] as const;

const k = (key: string) => key as MessageKey;
const roleName = (role: string) => t(k(`store.roles.${role}`));
const isStoreQuery = (key: readonly unknown[]) => String(key[0]).startsWith('/api/v1/seller/');

function messageOf(error: unknown): string {
  return error instanceof ApiError ? error.message : t('common.error');
}

function fieldErrorsOf(error: unknown): Record<string, string> {
  return error instanceof ApiError ? error.fieldErrors : {};
}

/** SPEC-SEL-001 no Portal do Parceiro: convites, cadastro da loja e a loja escolhida. */
export function StorePortal({ session }: { session: AuthSession }) {
  const queryClient = useQueryClient();
  const sellers = useListMySellers();
  const invitations = useListMyInvitations();
  const list = sellers.data?.data ?? [];
  const [chosen, setChosen] = useState<string>();
  const sellerId = list.some((s) => s.id === chosen) ? chosen : list[0]?.id;
  currentSellerId = sellerId;

  useEffect(() => {
    queryClient.removeQueries({ predicate: (q) => isStoreQuery(q.queryKey) });
  }, [sellerId, queryClient]);

  /** Depois de cadastrar ou aceitar convite: token novo (com a loja) e lista atualizada. */
  async function joined(newSellerId?: string) {
    await session.renew();
    if (newSellerId) setChosen(newSellerId);
    await queryClient.invalidateQueries({ queryKey: getListMySellersQueryKey() });
    await queryClient.invalidateQueries({ queryKey: getListMyInvitationsQueryKey() });
  }

  if (sellers.isLoading) return null;
  const current = list.find((s) => s.id === sellerId);

  return (
    <Stack spacing={2}>
      <InvitationsCard invitations={invitations.data?.data ?? []} onAccepted={(id) => joined(id)} />
      {current ? (
        <>
          {list.length > 1 && (
            <TextField select label={t('store.pick')} value={current.id} onChange={(e) => setChosen(e.target.value)} size="small">
              {list.map((s) => (
                <MenuItem key={s.id} value={s.id}>
                  {s.tradeName} · {t(k(`store.statusShort.${s.status}`))}
                </MenuItem>
              ))}
            </TextField>
          )}
          <StoreView key={current.id} />
        </>
      ) : (
        <CreateStoreCard onCreated={(id) => joined(id)} />
      )}
    </Stack>
  );
}

function InvitationsCard({
  invitations,
  onAccepted,
}: {
  invitations: { id: string; sellerId: string; tradeName: string; role: string }[];
  onAccepted: (sellerId: string) => Promise<void>;
}) {
  const [error, setError] = useState<string>();
  if (invitations.length === 0) return null;
  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" fontWeight={700} gutterBottom>
          {t('store.invitations')}
        </Typography>
        {invitations.map((i) => (
          <Stack key={i.id} direction="row" alignItems="center" justifyContent="space-between" spacing={1} sx={{ py: 0.5 }}>
            <Typography>{t('store.invitedAs', { store: i.tradeName, role: roleName(i.role) })}</Typography>
            <Button
              variant="contained"
              size="small"
              onClick={async () => {
                try {
                  await acceptInvitation(i.id);
                  await onAccepted(i.sellerId);
                } catch (e) {
                  setError(messageOf(e));
                }
              }}
            >
              {t('store.accept')}
            </Button>
          </Stack>
        ))}
        {error && <Alert severity="error">{error}</Alert>}
      </CardContent>
    </Card>
  );
}

/** Primeiro passo do assistente: CNPJ (RN-SEL-05). Dados e endereço vêm da Receita e são revisados em seguida. */
function CreateStoreCard({ onCreated }: { onCreated: (sellerId: string) => Promise<void> }) {
  const [cnpj, setCnpj] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function create(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(undefined);
    try {
      const created = await createSeller({ cnpj });
      await onCreated((created.data as MySellerDto).id);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" fontWeight={700} gutterBottom>
          {t('store.create')}
        </Typography>
        <Typography color="text.secondary" sx={{ mb: 1.5 }}>
          {t('store.none')}
        </Typography>
        <Stack component="form" onSubmit={create} spacing={1.5}>
          <TextField label={t('store.cnpj')} value={cnpj} onChange={(e) => setCnpj(e.target.value)} helperText={t('store.cnpjHelp')} fullWidth />
          <Button type="submit" variant="contained" disabled={busy || cnpj.replace(/\W/g, '').length < 14}>
            {t('store.continue')}
          </Button>
          {error && <Alert severity="error">{error}</Alert>}
        </Stack>
      </CardContent>
    </Card>
  );
}

function StoreView() {
  const profile = useGetSellerProfile();
  const [picked, setTab] = useState<string>();
  const store = profile.data?.data;
  if (!store) return null;

  const canEdit = store.myRole === 'owner' || store.myRole === 'manager';
  const tabs = [
    ...(store.status === 'approved' && store.myRole !== 'finance' && store.myRole !== 'courier' ? ['orders'] : []),
    ...(store.status === 'approved' && store.myRole !== 'courier' ? ['returns'] : []),
    ...(store.status === 'approved' ? ['hours'] : []),
    ...(store.status === 'approved' && store.myRole !== 'courier' ? ['reviews'] : []),
    ...(store.status === 'approved' && (store.myRole === 'owner' || store.myRole === 'manager' || store.myRole === 'attendant') ? ['support'] : []),
    'profile',
    'menu',
    'products',
    'delivery',
    ...(canEdit ? ['team', 'licenses', 'integrations'] : []),
    ...(store.myRole === 'owner' ? ['payout'] : []),
    ...(store.status === 'approved' && (store.myRole === 'owner' || store.myRole === 'finance') ? ['finance'] : []),
    ...(store.myRole === 'owner' ? ['activity'] : []),
  ];
  const tab = picked && tabs.includes(picked) ? picked : tabs[0];

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack direction="row" alignItems="center" spacing={1.5} sx={{ mb: 1 }}>
          {(store.logoThumbUrl || store.logoUrl) && (
            <Box
              component="img"
              src={apiUrl(store.logoThumbUrl ?? store.logoUrl!)}
              alt={t('store.branding.logoAlt', { name: store.tradeName })}
              sx={{ width: 40, height: 40, borderRadius: 1.5, objectFit: 'cover', flexShrink: 0 }}
            />
          )}
          <Typography variant="h5" component="h2" fontWeight={800}>
            {store.tradeName}
          </Typography>
          <Chip size="small" label={t(k(`store.statusShort.${store.status}`))} color={store.status === 'approved' ? 'success' : 'default'} />
        </Stack>
        <Alert severity={store.status === 'approved' ? 'success' : store.reviewNote ? 'warning' : 'info'} sx={{ mb: 1 }}>
          {t(k(`store.status.${store.status}`), { note: store.reviewNote ?? '' })}
        </Alert>
        <Tabs value={tab} onChange={(_, v: string) => setTab(v)} variant="scrollable" allowScrollButtonsMobile sx={{ mb: 2 }}>
          {tabs.map((name) => (
            <Tab key={name} value={name} label={t(k(`store.tabs.${name}`))} />
          ))}
        </Tabs>
        {tab === 'orders' && <OrdersTab sellerId={store.id} myRole={store.myRole} />}
        {tab === 'returns' && <ReturnsTab canEdit={canEdit} />}
        {tab === 'hours' && <HoursTab canEdit={canEdit} myRole={store.myRole} />}
        {tab === 'reviews' && <ReviewsTab />}
        {tab === 'support' && <SupportTab />}
        {tab === 'finance' && <FinanceTab />}
        {tab === 'profile' && <ProfileTab store={store} canEdit={canEdit} />}
        {tab === 'menu' && <MenuEditor canEdit={canEdit} />}
        {tab === 'products' && <ProductsTab canEdit={canEdit} myRole={store.myRole} onOpenIntegrations={canEdit ? () => setTab('integrations') : undefined} />}
        {tab === 'delivery' && <DeliveryZonesTab canEdit={canEdit} />}
        {tab === 'team' && <TeamTab />}
        {tab === 'licenses' && <LicensesTab />}
        {tab === 'integrations' && <IntegrationsTab canEdit={canEdit} />}
        {tab === 'payout' && <PayoutTab hasPayout={store.hasPayout} />}
        {tab === 'activity' && <ActivityTab />}
      </CardContent>
    </Card>
  );
}

const addressFields = ['zipCode', 'street', 'number', 'complement', 'district', 'city', 'state'] as const;
type AddressForm = Record<(typeof addressFields)[number], string>;

function ProfileTab({ store, canEdit }: { store: SellerProfileDto; canEdit: boolean }) {
  const queryClient = useQueryClient();
  const [tradeName, setTradeName] = useState(store.tradeName);
  const [phone, setPhone] = useState(store.publicPhone ?? '');
  const [address, setAddress] = useState<AddressForm>({
    zipCode: store.address?.zipCode ?? '',
    street: store.address?.street ?? '',
    number: store.address?.number ?? '',
    complement: store.address?.complement ?? '',
    district: store.address?.district ?? '',
    city: store.address?.city ?? '',
    state: store.address?.state ?? '',
  });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();
  const editable = canEdit && store.status !== 'in_review' && store.status !== 'rejected';
  const canSubmit = store.myRole === 'owner' && (store.status === 'draft' || store.status === 'changes_requested');

  async function save(event?: FormEvent): Promise<boolean> {
    event?.preventDefault();
    setErrors({});
    setMessage(undefined);
    try {
      await updateSellerProfile({ tradeName, publicPhone: phone || null, address: address.zipCode ? { ...address, complement: address.complement || null } : null });
      await queryClient.invalidateQueries({ queryKey: getGetSellerProfileQueryKey() });
      setMessage({ ok: true, text: t('store.saved') });
      return true;
    } catch (e) {
      setErrors(fieldErrorsOf(e));
      setMessage({ ok: false, text: messageOf(e) });
      return false;
    }
  }

  async function submit() {
    if (!(await save())) return;
    try {
      await submitSeller();
      await queryClient.invalidateQueries({ queryKey: getGetSellerProfileQueryKey() });
      await queryClient.invalidateQueries({ queryKey: getListMySellersQueryKey() });
      setMessage({ ok: true, text: t('store.submitted') });
    } catch (e) {
      setMessage({ ok: false, text: messageOf(e) });
    }
  }

  return (
    <Stack spacing={2}>
      <StoreBranding
        store={store}
        editable={editable}
        onChanged={() => queryClient.invalidateQueries({ queryKey: getGetSellerProfileQueryKey() })}
      />
      <Stack component="form" onSubmit={save} spacing={1.5}>
        <Typography color="text.secondary">
          {t('store.cnpj')}: {store.cnpj} · {t('store.legalName')}: {store.legalName}
        </Typography>
      <TextField label={t('store.tradeName')} value={tradeName} onChange={(e) => setTradeName(e.target.value)} disabled={!editable} />
      <TextField
        label={t('store.publicPhone')}
        value={phone}
        onChange={(e) => setPhone(e.target.value)}
        disabled={!editable}
        inputMode="tel"
        error={!!errors.publicPhone}
        helperText={errors.publicPhone}
      />
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', sm: 'repeat(4, 1fr)' }, gap: 1.5 }}>
        {addressFields.map((field) => (
          <TextField
            key={field}
            label={t(k(`store.${field}`))}
            value={address[field]}
            onChange={(e) => setAddress({ ...address, [field]: e.target.value })}
            disabled={!editable}
            error={!!errors[field]}
            helperText={errors[field]}
            sx={field === 'street' ? { gridColumn: { xs: '1 / -1', sm: 'span 2' } } : undefined}
          />
        ))}
      </Box>
      {editable && (
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
          <Button type="submit" variant="outlined">
            {t('common.save')}
          </Button>
          {canSubmit && (
            <Button variant="contained" onClick={() => void submit()}>
              {t('store.submit')}
            </Button>
          )}
        </Stack>
      )}
      {message && <Alert severity={message.ok ? 'success' : 'error'}>{message.text}</Alert>}
      </Stack>
    </Stack>
  );
}

function TeamTab() {
  const queryClient = useQueryClient();
  const members = useListSellerMembers();
  const invitations = useListSellerInvitations();
  const [phone, setPhone] = useState('');
  const [role, setRole] = useState<string>('attendant');
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: getListSellerMembersQueryKey() });
      await queryClient.invalidateQueries({ queryKey: getListSellerInvitationsQueryKey() });
    } catch (e) {
      setError(messageOf(e));
    }
  }

  return (
    <Stack spacing={2}>
      <Typography fontWeight={700}>{t('store.members')}</Typography>
      <List disablePadding>
        {(members.data?.data ?? []).map((m) => (
          <ListItem
            key={m.accountId}
            divider
            secondaryAction={
              m.role === 'owner' ? undefined : (
                <Button size="small" color="error" onClick={() => void run(() => removeSellerMember(m.accountId))}>
                  {t('store.remove')}
                </Button>
              )
            }
          >
            <ListItemText primary={`${m.name ?? t('store.noName')} · ${roleName(m.role)}`} secondary={m.maskedPhone} />
          </ListItem>
        ))}
      </List>
      {(invitations.data?.data ?? []).length > 0 && (
        <>
          <Typography fontWeight={700}>{t('store.pendingInvites')}</Typography>
          <List disablePadding>
            {(invitations.data?.data ?? []).map((i) => (
              <ListItem
                key={i.id}
                divider
                secondaryAction={
                  <Button size="small" onClick={() => void run(() => revokeSellerInvitation(i.id))}>
                    {t('store.revoke')}
                  </Button>
                }
              >
                <ListItemText
                  primary={`${i.phone} · ${roleName(i.role)}`}
                  secondary={t('store.expiresAt', { date: new Date(i.expiresAt).toLocaleDateString('pt-BR') })}
                />
              </ListItem>
            ))}
          </List>
        </>
      )}
      <Stack
        component="form"
        direction={{ xs: 'column', sm: 'row' }}
        spacing={1}
        onSubmit={(e: FormEvent) => {
          e.preventDefault();
          void run(async () => {
            await inviteSellerMember({ phone, role });
            setPhone('');
          });
        }}
      >
        <TextField label={t('store.invitePhone')} value={phone} onChange={(e) => setPhone(e.target.value)} inputMode="tel" size="small" fullWidth />
        <TextField select label={t('store.role')} value={role} onChange={(e) => setRole(e.target.value)} size="small" sx={{ minWidth: 180 }}>
          {roles.map((r) => (
            <MenuItem key={r} value={r}>
              {roleName(r)}
            </MenuItem>
          ))}
        </TextField>
        <Button type="submit" variant="contained" disabled={phone.replace(/\D/g, '').length < 10}>
          {t('store.invite')}
        </Button>
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

/** Documento da licença (SPEC-SEL-001): enviado pelo celular ou computador, visto só por dono/gerente e pela revisão. */
function LicenseDocument({ licenseId, hasDocument, onSent, onError }: { licenseId: string; hasDocument: boolean; onSent: () => Promise<unknown>; onError: (m?: string) => void }) {
  const input = useRef<HTMLInputElement>(null);
  return (
    <Stack direction="row" spacing={1}>
      <input
        ref={input}
        type="file"
        hidden
        accept="application/pdf,image/jpeg,image/png"
        data-testid="license-document-input"
        onChange={async (e) => {
          const file = e.target.files?.[0];
          e.target.value = '';
          if (!file) return;
          onError(undefined);
          try {
            await uploadSellerLicenseDocument(licenseId, { file });
            await onSent();
          } catch (err) {
            onError(messageOf(err));
          }
        }}
      />
      {hasDocument && (
        <Button size="small" onClick={async () => openBlob((await getSellerLicenseDocument(licenseId)).data as unknown as Blob, 'licenca')}>
          {t('store.viewDocument')}
        </Button>
      )}
      <Button size="small" variant="outlined" onClick={() => input.current?.click()} title={t('store.documentHelp')}>
        {hasDocument ? t('store.replaceDocument') : t('store.sendDocument')}
      </Button>
    </Stack>
  );
}

function LicensesTab() {
  const queryClient = useQueryClient();
  const licenses = useListSellerLicenses();
  const [type, setType] = useState<string>('anp_glp_reseller');
  const [number, setNumber] = useState('');
  const [validUntil, setValidUntil] = useState('');
  const [error, setError] = useState<string>();

  async function add(event: FormEvent) {
    event.preventDefault();
    setError(undefined);
    try {
      await addSellerLicense({ type, number, validUntil });
      setNumber('');
      setValidUntil('');
      await queryClient.invalidateQueries({ queryKey: getListSellerLicensesQueryKey() });
    } catch (e) {
      setError(messageOf(e));
    }
  }

  return (
    <Stack spacing={2}>
      <Typography color="text.secondary">{t('store.licensesHelp')}</Typography>
      <List disablePadding>
        {(licenses.data?.data ?? []).map((l) => (
          <ListItem key={l.id} divider>
            <ListItemText
              primary={`${t(k(`store.licenseTypes.${l.type}`))} · ${l.number}`}
              secondary={`${new Date(`${l.validUntil}T12:00:00`).toLocaleDateString('pt-BR')} · ${t(k(`store.licenseStatus.${l.status}`))}${l.rejectionReason ? ` · ${l.rejectionReason}` : ''}${l.hasDocument ? '' : ` · ${t('store.noDocument')}`}`}
            />
            <LicenseDocument licenseId={l.id} hasDocument={!!l.hasDocument} onSent={() => queryClient.invalidateQueries({ queryKey: getListSellerLicensesQueryKey() })} onError={setError} />
          </ListItem>
        ))}
      </List>
      <Stack component="form" onSubmit={add} spacing={1}>
        <TextField select label={t('store.licenseType')} value={type} onChange={(e) => setType(e.target.value)} size="small">
          {licenseTypes.map((lt) => (
            <MenuItem key={lt} value={lt}>
              {t(k(`store.licenseTypes.${lt}`))}
            </MenuItem>
          ))}
        </TextField>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
          <TextField label={t('store.licenseNumber')} value={number} onChange={(e) => setNumber(e.target.value)} size="small" fullWidth />
          <TextField
            label={t('store.validUntil')}
            type="date"
            value={validUntil}
            onChange={(e) => setValidUntil(e.target.value)}
            size="small"
            slotProps={{ inputLabel: { shrink: true } }}
          />
        </Stack>
        <Button type="submit" variant="contained" disabled={!number.trim() || !validUntil}>
          {t('store.addLicense')}
        </Button>
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

/** "Atividade da equipe": só o dono (SPEC-AUD-001 RN-AUD-05, CA-AUD-04). */
function ActivityTab() {
  const trail = useListSellerAuditTrail();
  return (
    <Stack spacing={1}>
      <Typography color="text.secondary">{t('audit.help')}</Typography>
      <AuditTrailList entries={(trail.data?.data as PagedResultOfAuditEntryDto | undefined)?.items ?? []} />
    </Stack>
  );
}

function PayoutTab({ hasPayout }: { hasPayout: boolean }) {
  const queryClient = useQueryClient();
  const [pixKey, setPixKey] = useState('');
  const [message, setMessage] = useState<{ ok: boolean; text: string }>();

  async function save(event: FormEvent) {
    event.preventDefault();
    try {
      await setSellerPayout({ pixKey });
      setPixKey('');
      await queryClient.invalidateQueries({ queryKey: getGetSellerProfileQueryKey() });
      setMessage({ ok: true, text: t('store.payoutSet') });
    } catch (e) {
      setMessage({ ok: false, text: messageOf(e) });
    }
  }

  return (
    <Stack component="form" onSubmit={save} spacing={1.5}>
      <Typography color="text.secondary">{hasPayout ? t('store.payoutSet') : t('store.payoutHelp')}</Typography>
      <TextField label={t('store.pixKey')} value={pixKey} onChange={(e) => setPixKey(e.target.value)} size="small" />
      <Button type="submit" variant="contained" disabled={!pixKey.trim()}>
        {t('common.save')}
      </Button>
      {message && <Alert severity={message.ok ? 'success' : 'error'}>{message.text}</Alert>}
    </Stack>
  );
}

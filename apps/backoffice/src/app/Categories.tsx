'use client';

import { useEffect, useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import List from '@mui/material/List';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  createCategory,
  deleteCategory,
  getCategoryHistory,
  getGetCategoryHistoryQueryKey,
  getListCategoriesQueryKey,
  hideCategory,
  listCategories,
  moveCategory,
  setCategoryAttributes,
  setCategoryRules,
  showCategory,
  updateCategory,
  type AdminCategoryDto,
  type AttributeDto,
  type CategoryChangeDto,
  type DeleteCategoryResultDto,
  type RulesDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;
const verticals = ['delivery', 'stores', 'classifieds'] as const;
const licenseTypes = ['anp_glp_reseller', 'operating_permit', 'sanitary_license', 'afe', 'crf'] as const;
const attributeTypes = ['text', 'number', 'list', 'boolean'] as const;

const message = (e: unknown) => (e instanceof ApiError ? (e.status === 403 ? t('taxonomy.noAccess') : e.message) : t('common.error'));

function describeRules(rules: RulesDto) {
  const parts = [
    ...rules.requiredLicenses.map((l) => t(k(`store.licenseTypes.${l}`))),
    rules.minimumAge ? t('taxonomy.age', { age: rules.minimumAge }) : null,
    rules.prohibited ? t('taxonomy.prohibited') : null,
    rules.saleFrom && rules.saleTo ? `${rules.saleFrom}–${rules.saleTo}` : null,
  ].filter(Boolean);
  return parts.length ? parts.join(' · ') : t('taxonomy.noRules');
}

/** Árvore de categorias, regras, atributos e histórico (SPEC-TAX-001 §6.6). Exige taxonomy.manage. */
export function Categories() {
  const queryClient = useQueryClient();
  const [vertical, setVertical] = useState<(typeof verticals)[number]>('delivery');
  const [selectedId, setSelectedId] = useState<string>();
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const params = { vertical };
  const categories = useQuery({
    queryKey: getListCategoriesQueryKey(params),
    queryFn: async () => (await listCategories(params)).data as AdminCategoryDto[],
    retry: false,
  });
  const all = categories.data ?? [];
  const selected = all.find((c) => c.id === selectedId);

  async function run(action: () => Promise<unknown>, done?: string) {
    setError(undefined);
    setNotice(undefined);
    try {
      await action();
      if (done) setNotice(done);
      await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/admin/categories') });
    } catch (e) {
      setError(message(e));
    }
  }

  // Ordem de exibição: pré-ordem da árvore, irmãs pela posição.
  const ordered: AdminCategoryDto[] = [];
  const walk = (parentId: string | null) =>
    all
      .filter((c) => c.parentId === parentId)
      .sort((a, b) => a.position - b.position || a.name.localeCompare(b.name))
      .forEach((c) => {
        ordered.push(c);
        walk(c.id);
      });
  walk(null);

  function move(c: AdminCategoryDto, delta: number) {
    void run(() => moveCategory(c.id, { parentId: c.parentId, position: Math.max(0, c.position + delta) }));
  }

  if (categories.error) return <Alert severity="error">{message(categories.error)}</Alert>;

  return (
    <Stack spacing={2}>
      <Alert severity="info">{t('taxonomy.help')}</Alert>
      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}
      <TextField
        select
        size="small"
        label={t('taxonomy.vertical')}
        value={vertical}
        onChange={(e) => {
          setVertical(e.target.value as (typeof verticals)[number]);
          setSelectedId(undefined);
        }}
        sx={{ maxWidth: 240 }}
      >
        {verticals.map((v) => (
          <MenuItem key={v} value={v}>
            {t(k(`verticals.${v}`))}
          </MenuItem>
        ))}
      </TextField>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} alignItems="flex-start">
        <Card variant="outlined" sx={{ flex: 1, minWidth: 280, width: '100%' }}>
          <List dense aria-label={t('taxonomy.title')}>
            {ordered.map((c) => (
              <ListItemButton key={c.id} selected={c.id === selectedId} onClick={() => setSelectedId(c.id)} sx={{ pl: 1 + (c.depth - 1) * 3 }}>
                <ListItemText
                  primary={c.name}
                  secondary={describeRules(c.rules)}
                  slotProps={{ primary: { sx: { textDecoration: c.hidden ? 'line-through' : undefined } } }}
                />
                {c.hidden && <Chip size="small" label={t('taxonomy.hidden')} sx={{ mr: 0.5 }} />}
                <IconButton size="small" aria-label={`${t('taxonomy.moveUp')}: ${c.name}`} onClick={(e) => (e.stopPropagation(), move(c, -1))}>
                  ↑
                </IconButton>
                <IconButton size="small" aria-label={`${t('taxonomy.moveDown')}: ${c.name}`} onClick={(e) => (e.stopPropagation(), move(c, 1))}>
                  ↓
                </IconButton>
              </ListItemButton>
            ))}
          </List>
          <Divider />
          <NewCategory
            vertical={vertical}
            parent={null}
            label={t('taxonomy.newRoot')}
            onCreated={(id) => void run(async () => setSelectedId(id), t('taxonomy.saved'))}
          />
        </Card>
        <Card variant="outlined" sx={{ flex: 2, width: '100%' }}>
          <CardContent>
            {selected ? (
              <CategoryPanel
                key={selected.id}
                category={selected}
                run={run}
                onDeleted={(result) => {
                  if (result.deleted) setSelectedId(undefined);
                  setNotice(result.deleted ? t('taxonomy.removed') : t('taxonomy.removedHidden'));
                }}
                onCreated={(id) => void run(async () => setSelectedId(id), t('taxonomy.saved'))}
              />
            ) : (
              <Typography color="text.secondary">{t('taxonomy.empty')}</Typography>
            )}
          </CardContent>
        </Card>
      </Stack>
    </Stack>
  );
}

function NewCategory({ vertical, parent, label, onCreated }: { vertical: string; parent: string | null; label: string; onCreated: (id: string) => void }) {
  const [name, setName] = useState('');
  const [error, setError] = useState<string>();
  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(undefined);
    try {
      const response = await createCategory({ vertical, parentId: parent, name, slug: null, icon: null, rules: null });
      setName('');
      onCreated((response.data as { id: string }).id);
    } catch (e) {
      setError(message(e));
    }
  }

  return (
    <Stack component="form" direction="row" spacing={1} sx={{ p: 1.5 }} onSubmit={submit} alignItems="flex-start">
      <TextField size="small" label={label} value={name} onChange={(e) => setName(e.target.value)} error={!!error} helperText={error} sx={{ flex: 1 }} />
      <Button type="submit" variant="outlined" disabled={name.trim().length < 2}>
        {t('taxonomy.create')}
      </Button>
    </Stack>
  );
}

function CategoryPanel({
  category,
  run,
  onDeleted,
  onCreated,
}: {
  category: AdminCategoryDto;
  run: (action: () => Promise<unknown>, done?: string) => Promise<void>;
  onDeleted: (result: DeleteCategoryResultDto) => void;
  onCreated: (id: string) => void;
}) {
  const [details, setDetails] = useState({ name: category.name, icon: category.icon ?? '' });
  const [rules, setRules] = useState<RulesDto>(category.rules);
  const [attributes, setAttributes] = useState<AttributeDto[]>(category.attributes);
  useEffect(() => setRules(category.rules), [category.rules]);

  const inheritedAttributes = category.inheritedAttributes as AttributeDto[];
  const history = useQuery({
    queryKey: getGetCategoryHistoryQueryKey(category.id),
    queryFn: async () => (await getCategoryHistory(category.id)).data as CategoryChangeDto[],
  });

  const toggleLicense = (license: string) =>
    setRules({
      ...rules,
      requiredLicenses: rules.requiredLicenses.includes(license) ? rules.requiredLicenses.filter((l) => l !== license) : [...rules.requiredLicenses, license],
    });
  const setAttribute = (index: number, patch: Partial<AttributeDto>) => setAttributes(attributes.map((a, i) => (i === index ? { ...a, ...patch } : a)));

  return (
    <Stack spacing={2}>
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        <Typography variant="h6" component="h3" sx={{ flex: 1 }}>
          {category.name} <Typography component="span" color="text.secondary">/{category.slug}</Typography>
        </Typography>
        <Button variant="outlined" onClick={() => void run(() => (category.hidden ? showCategory(category.id) : hideCategory(category.id)), t('taxonomy.saved'))}>
          {category.hidden ? t('taxonomy.show') : t('taxonomy.hide')}
        </Button>
        <Button
          variant="outlined"
          color="error"
          onClick={() => void run(async () => onDeleted((await deleteCategory(category.id)).data as DeleteCategoryResultDto))}
        >
          {t('taxonomy.remove')}
        </Button>
      </Stack>

      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
        <TextField size="small" label={t('taxonomy.name')} value={details.name} onChange={(e) => setDetails({ ...details, name: e.target.value })} sx={{ flex: 2 }} />
        <TextField size="small" label={t('taxonomy.icon')} value={details.icon} onChange={(e) => setDetails({ ...details, icon: e.target.value })} sx={{ flex: 1 }} />
        <Button variant="outlined" onClick={() => void run(() => updateCategory(category.id, { name: details.name, slug: null, icon: details.icon || null }), t('taxonomy.saved'))}>
          {t('taxonomy.save')}
        </Button>
      </Stack>

      <Divider />
      <Typography variant="subtitle1" component="h4">
        {t('taxonomy.rules')}
      </Typography>
      {category.parentId && (
        <Typography variant="body2" color="text.secondary">
          {t('taxonomy.inherited', { rules: describeRules(category.inheritedRules) })}
        </Typography>
      )}
      <Stack direction="row" flexWrap="wrap" useFlexGap columnGap={1} aria-label={t('taxonomy.licenses')} role="group">
        {licenseTypes.map((license) => (
          <FormControlLabel
            key={license}
            control={<Checkbox size="small" checked={rules.requiredLicenses.includes(license)} onChange={() => toggleLicense(license)} />}
            label={t(k(`store.licenseTypes.${license}`))}
          />
        ))}
      </Stack>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ sm: 'center' }}>
        <TextField
          size="small"
          type="number"
          label={t('taxonomy.minimumAge')}
          value={rules.minimumAge ?? ''}
          onChange={(e) => setRules({ ...rules, minimumAge: e.target.value ? Number(e.target.value) : null })}
          sx={{ width: 140 }}
        />
        <TextField size="small" type="time" label={t('taxonomy.saleFrom')} value={rules.saleFrom ?? ''} onChange={(e) => setRules({ ...rules, saleFrom: e.target.value || null })} slotProps={{ inputLabel: { shrink: true } }} />
        <TextField size="small" type="time" label={t('taxonomy.saleTo')} value={rules.saleTo ?? ''} onChange={(e) => setRules({ ...rules, saleTo: e.target.value || null })} slotProps={{ inputLabel: { shrink: true } }} />
        <FormControlLabel control={<Checkbox checked={rules.prohibited} onChange={(e) => setRules({ ...rules, prohibited: e.target.checked })} />} label={t('taxonomy.prohibited')} />
      </Stack>
      <Button variant="contained" sx={{ alignSelf: 'flex-start' }} onClick={() => void run(() => setCategoryRules(category.id, rules), t('taxonomy.saved'))}>
        {t('taxonomy.save')}
      </Button>

      <Divider />
      <Typography variant="subtitle1" component="h4">
        {t('taxonomy.attributes')}
      </Typography>
      {inheritedAttributes.length > 0 && (
        <Typography variant="body2" color="text.secondary">
          {t('taxonomy.inheritedAttributes', { list: inheritedAttributes.map((a) => a.label).join(', ') })}
        </Typography>
      )}
      {attributes.map((a, index) => (
        <Stack key={index} direction={{ xs: 'column', md: 'row' }} spacing={1} alignItems={{ md: 'center' }}>
          <TextField size="small" label={t('taxonomy.attributeKey')} value={a.key} onChange={(e) => setAttribute(index, { key: e.target.value })} sx={{ width: 140 }} />
          <TextField size="small" label={t('taxonomy.attributeLabel')} value={a.label} onChange={(e) => setAttribute(index, { label: e.target.value })} />
          <TextField select size="small" label={t('taxonomy.attributeType')} value={a.type} onChange={(e) => setAttribute(index, { type: e.target.value })} sx={{ width: 130 }}>
            {attributeTypes.map((type) => (
              <MenuItem key={type} value={type}>
                {t(k(`taxonomy.attributeTypes.${type}`))}
              </MenuItem>
            ))}
          </TextField>
          {a.type === 'list' && (
            <TextField
              size="small"
              label={t('taxonomy.attributeOptions')}
              value={a.options.join(', ')}
              onChange={(e) => setAttribute(index, { options: e.target.value.split(',').map((o) => o.trimStart()) })}
              sx={{ flex: 1 }}
            />
          )}
          <FormControlLabel control={<Checkbox size="small" checked={a.required} onChange={(e) => setAttribute(index, { required: e.target.checked })} />} label={t('taxonomy.attributeRequired')} />
          <Button size="small" color="error" onClick={() => setAttributes(attributes.filter((_, i) => i !== index))}>
            {t('taxonomy.removeAttribute')}
          </Button>
        </Stack>
      ))}
      <Stack direction="row" spacing={1}>
        <Button variant="outlined" onClick={() => setAttributes([...attributes, { key: '', label: '', type: 'text', options: [], required: false }])}>
          {t('taxonomy.addAttribute')}
        </Button>
        <Button
          variant="contained"
          onClick={() =>
            void run(
              () => setCategoryAttributes(category.id, { attributes: attributes.map((a) => ({ ...a, options: a.options.map((o) => o.trim()).filter(Boolean) })) }),
              t('taxonomy.saved'),
            )
          }
        >
          {t('taxonomy.save')}
        </Button>
      </Stack>

      {category.depth < 3 && (
        <>
          <Divider />
          <NewCategory vertical={category.vertical} parent={category.id} label={t('taxonomy.newChild')} onCreated={onCreated} />
        </>
      )}

      <Divider />
      <Typography variant="subtitle1" component="h4">
        {t('taxonomy.history')}
      </Typography>
      {history.data?.length === 0 && <Typography color="text.secondary">{t('taxonomy.historyEmpty')}</Typography>}
      <List dense aria-label={t('taxonomy.history')}>
        {history.data?.map((h, index) => (
          <ListItemText
            key={index}
            primary={t(k(`taxonomy.historyKinds.${h.kind}`))}
            secondary={
              <>
                {t('taxonomy.historyBy', { when: new Date(h.changedAt).toLocaleString('pt-BR'), who: h.changedBy ?? '—' })}
                {h.before && h.kind === 'rules' && (
                  <>
                    <br />
                    {t('taxonomy.before')}: {describeRules(JSON.parse(h.before) as RulesDto)}
                  </>
                )}
                {h.after && h.kind === 'rules' && (
                  <>
                    <br />
                    {t('taxonomy.after')}: {describeRules(JSON.parse(h.after) as RulesDto)}
                  </>
                )}
              </>
            }
          />
        ))}
      </List>
    </Stack>
  );
}

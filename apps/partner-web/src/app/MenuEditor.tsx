'use client';

import { useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  createCatalogItem,
  createOptionGroup,
  deactivateCatalogItem,
  deleteCatalogItem,
  getCategoryTree,
  getGetCategoryTreeQueryKey,
  getGetSellerMenuQueryKey,
  getSellerMenu,
  markItemAvailable,
  markItemSoldOut,
  publishCatalogItem,
  setMenuLayout,
  updateCatalogItem,
  updateOptionGroup,
  type AttributeDto,
  type CategoryNodeDto,
  type ItemDto,
  type ItemRequest,
  type OptionGroupDto,
  type SellerMenuDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { ItemPhotos } from './ItemPhotos';
import { PriceTag } from '@mawi-market/ui';

const k = (key: string) => key as MessageKey;
const statusColor = { active: 'success', sold_out: 'warning', blocked: 'error', draft: 'default', inactive: 'default' } as const;
const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** "59,90" → 5990. */
const toCents = (value: string) => Math.round(Number(value.replace(/\./g, '').replace(',', '.')) * 100) || 0;
const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const fromCents = (cents: number) => (cents / 100).toFixed(2).replace('.', ',');

type FlatCategory = { id: string; name: string; label: string; attributes: AttributeDto[] };

function flatten(nodes: CategoryNodeDto[], prefix = ''): FlatCategory[] {
  return nodes.flatMap((n) => {
    const label = prefix ? `${prefix} › ${n.name}` : n.name;
    return [{ id: n.id, name: n.name, label, attributes: n.attributes }, ...flatten(n.children as CategoryNodeDto[], label)];
  });
}

/** Editor de cardápio do Portal do Parceiro (SPEC-CAT-001 §6.6). Atendente só esgota e reativa. */
export function MenuEditor({ canEdit }: { canEdit: boolean }) {
  const queryClient = useQueryClient();
  const menu = useQuery({ queryKey: getGetSellerMenuQueryKey(), queryFn: async () => (await getSellerMenu()).data as SellerMenuDto });
  const tree = useQuery({
    queryKey: getGetCategoryTreeQueryKey({ vertical: 'delivery' }),
    queryFn: async () => (await getCategoryTree({ vertical: 'delivery' })).data as CategoryNodeDto[],
  });
  const [editing, setEditing] = useState<ItemDto | 'new'>();
  const [newSection, setNewSection] = useState('');
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();

  const data = menu.data;
  const categories = flatten(tree.data ?? []);

  async function run(action: () => Promise<unknown>, done?: string) {
    setError(undefined);
    setNotice(undefined);
    try {
      await action();
      if (done) setNotice(done);
      await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/seller/catalog') });
      return true;
    } catch (e) {
      setError(message(e));
      return false;
    }
  }

  if (!data) return null;

  const sections = [...data.sections].sort((a, b) => a.position - b.position);
  const itemsOf = (sectionId: string) => data.items.filter((i) => i.sectionId === sectionId).sort((a, b) => a.position - b.position);
  const layout = (order: { id: string | null; name: string; itemIds: string[] }[]) => run(() => setMenuLayout({ sections: order }), t('catalog.saved'));
  const currentLayout = () => sections.map((s) => ({ id: s.id as string | null, name: s.name, itemIds: itemsOf(s.id).map((i) => i.id) }));

  function swap<T>(list: T[], index: number, delta: number) {
    const target = index + delta;
    if (target < 0 || target >= list.length) return list;
    const copy = [...list];
    [copy[index], copy[target]] = [copy[target]!, copy[index]!];
    return copy;
  }

  return (
    <Stack spacing={2}>
      <Alert severity="info">{canEdit ? t('catalog.help') : t('catalog.attendantOnly')}</Alert>
      {notice && <Alert severity="success">{notice}</Alert>}
      {error && <Alert severity="error">{error}</Alert>}
      {sections.length === 0 && <Typography color="text.secondary">{t('catalog.noSections')}</Typography>}

      {sections.map((section, sectionIndex) => (
        <Card key={section.id} variant="outlined">
          <CardContent>
            <Stack direction="row" alignItems="center" spacing={1} sx={{ mb: 1 }}>
              <Typography variant="h6" component="h3" sx={{ flex: 1 }}>
                {section.name}
              </Typography>
              {canEdit && (
                <>
                  <IconButton size="small" aria-label={`${t('catalog.up')}: ${section.name}`} onClick={() => void layout(swap(currentLayout(), sectionIndex, -1))}>
                    ↑
                  </IconButton>
                  <IconButton size="small" aria-label={`${t('catalog.down')}: ${section.name}`} onClick={() => void layout(swap(currentLayout(), sectionIndex, 1))}>
                    ↓
                  </IconButton>
                </>
              )}
            </Stack>
            {itemsOf(section.id).length === 0 && <Typography color="text.secondary">{t('catalog.sectionEmpty')}</Typography>}
            <Stack divider={<Divider flexItem />} spacing={1}>
              {itemsOf(section.id).map((item, itemIndex) => (
                <Stack key={item.id} direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ sm: 'center' }} data-testid="menu-item">
                  <Stack sx={{ flex: 1 }}>
                    <Typography fontWeight={600}>{item.name}</Typography>
                    <Stack direction="row" spacing={1} alignItems="center">
                      {item.sizes.length > 0 ? (
                        <Typography variant="body2" fontWeight={700}>
                          {t('catalog.fromPrice', { price: brl.format(item.priceCents / 100) })}
                        </Typography>
                      ) : (
                        <PriceTag cents={item.priceCents} variant="body2" />
                      )}
                      <Chip
                        size="small"
                        label={`${t(k(`catalog.status.${item.status}`))}${item.blockReason ? ` · ${t(k(`catalog.blockReasons.${item.blockReason}`))}` : ''}`}
                        color={statusColor[item.status as keyof typeof statusColor] ?? 'default'}
                      />
                    </Stack>
                  </Stack>
                  <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap>
                    {item.status === 'active' && (
                      <Button size="small" color="warning" onClick={() => void run(() => markItemSoldOut(item.id))}>
                        {t('catalog.soldOut')}
                      </Button>
                    )}
                    {item.status === 'sold_out' && (
                      <Button size="small" color="success" onClick={() => void run(() => markItemAvailable(item.id))}>
                        {t('catalog.available')}
                      </Button>
                    )}
                    {canEdit && (
                      <>
                        {['draft', 'inactive', 'blocked'].includes(item.status) && (
                          <Button size="small" variant="contained" onClick={() => void run(() => publishCatalogItem(item.id))}>
                            {t('catalog.publish')}
                          </Button>
                        )}
                        {['active', 'sold_out'].includes(item.status) && (
                          <Button size="small" onClick={() => void run(() => deactivateCatalogItem(item.id))}>
                            {t('catalog.deactivate')}
                          </Button>
                        )}
                        <Button size="small" onClick={() => setEditing(item)}>
                          {t('catalog.editItem')}
                        </Button>
                        <IconButton
                          size="small"
                          aria-label={`${t('catalog.up')}: ${item.name}`}
                          onClick={() =>
                            void layout(currentLayout().map((s) => (s.id === section.id ? { ...s, itemIds: swap(s.itemIds, itemIndex, -1) } : s)))
                          }
                        >
                          ↑
                        </IconButton>
                        <IconButton
                          size="small"
                          aria-label={`${t('catalog.down')}: ${item.name}`}
                          onClick={() => void layout(currentLayout().map((s) => (s.id === section.id ? { ...s, itemIds: swap(s.itemIds, itemIndex, 1) } : s)))}
                        >
                          ↓
                        </IconButton>
                        <Button size="small" color="error" onClick={() => void run(() => deleteCatalogItem(item.id))}>
                          {t('catalog.remove')}
                        </Button>
                      </>
                    )}
                  </Stack>
                </Stack>
              ))}
            </Stack>
          </CardContent>
        </Card>
      ))}

      {canEdit && (
        <>
          <Stack
            component="form"
            direction="row"
            spacing={1}
            onSubmit={(e: FormEvent) => {
              e.preventDefault();
              void layout([...currentLayout(), { id: null, name: newSection, itemIds: [] }]).then((ok) => ok && setNewSection(''));
            }}
          >
            <TextField size="small" label={t('catalog.newSection')} value={newSection} onChange={(e) => setNewSection(e.target.value)} sx={{ flex: 1 }} />
            <Button type="submit" variant="outlined" disabled={newSection.trim().length < 2}>
              {t('catalog.addSection')}
            </Button>
          </Stack>
          {sections.length > 0 && !editing && (
            <Button variant="contained" onClick={() => setEditing('new')} sx={{ alignSelf: 'flex-start' }}>
              {t('catalog.newItem')}
            </Button>
          )}
          {editing && (
            <ItemForm
              key={editing === 'new' ? 'new' : editing.id}
              item={editing === 'new' ? undefined : (data.items.find((i) => i.id === editing.id) ?? editing)}
              onPhotosChanged={() => queryClient.invalidateQueries({ queryKey: getGetSellerMenuQueryKey() })}
              sections={sections}
              categories={categories}
              groups={data.optionGroups}
              onCancel={() => setEditing(undefined)}
              onSave={async (body, id) => {
                const ok = await run(() => (id ? updateCatalogItem(id, body) : createCatalogItem(body)), t('catalog.saved'));
                if (ok) setEditing(undefined);
              }}
            />
          )}
          <OptionGroups groups={data.optionGroups} run={run} />
        </>
      )}
    </Stack>
  );
}

type SizeRow = { id: string | null; name: string; price: string };

function ItemForm({
  item,
  sections,
  categories,
  groups,
  onCancel,
  onSave,
  onPhotosChanged,
}: {
  item?: ItemDto;
  onPhotosChanged: () => Promise<unknown>;
  sections: { id: string; name: string }[];
  categories: FlatCategory[];
  groups: OptionGroupDto[];
  onCancel: () => void;
  onSave: (body: ItemRequest, id?: string) => Promise<void>;
}) {
  const [form, setForm] = useState({
    name: item?.name ?? '',
    description: item?.description ?? '',
    sectionId: item?.sectionId ?? sections[0]?.id ?? '',
    categoryId: item?.categoryId ?? '',
    price: item && item.sizes.length === 0 ? fromCents(item.priceCents) : '',
    from: item?.availableFrom ?? '',
    to: item?.availableTo ?? '',
    halfAndHalf: item?.allowsHalfAndHalf ?? false,
  });
  const [sizes, setSizes] = useState<SizeRow[]>(item?.sizes.map((s) => ({ id: s.id, name: s.name, price: fromCents(s.priceCents) })) ?? []);
  const [groupIds, setGroupIds] = useState<string[]>(item?.optionGroupIds ?? []);
  const [attributes, setAttributes] = useState<Record<string, string>>({ ...((item?.attributes as Record<string, string> | null) ?? {}) });
  const category = categories.find((c) => c.id === form.categoryId);

  function submit(event: FormEvent) {
    event.preventDefault();
    const keys = new Set(category?.attributes.map((a) => a.key));
    void onSave(
      {
        sectionId: form.sectionId,
        categoryId: form.categoryId,
        name: form.name,
        description: form.description || null,
        priceCents: sizes.length ? 0 : toCents(form.price),
        sizes: sizes.map((s) => ({ id: s.id, name: s.name, priceCents: toCents(s.price) })),
        optionGroupIds: groupIds,
        attributes: Object.fromEntries(Object.entries(attributes).filter(([key, value]) => keys.has(key) && value !== '')),
        availableFrom: form.from || null,
        availableTo: form.to || null,
        allowsHalfAndHalf: form.halfAndHalf,
      },
      item?.id,
    );
  }

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack component="form" spacing={1.5} onSubmit={submit} aria-label={item ? t('catalog.editItem') : t('catalog.newItem')}>
          <Typography variant="h6" component="h3">
            {item ? t('catalog.editItem') : t('catalog.newItem')}
          </Typography>
          <TextField size="small" label={t('catalog.name')} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required />
          <TextField size="small" label={t('catalog.description')} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} multiline minRows={2} />
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
            <TextField select size="small" label={t('catalog.section')} value={form.sectionId} onChange={(e) => setForm({ ...form, sectionId: e.target.value })} sx={{ flex: 1 }}>
              {sections.map((s) => (
                <MenuItem key={s.id} value={s.id}>
                  {s.name}
                </MenuItem>
              ))}
            </TextField>
            <TextField select size="small" label={t('catalog.category')} value={form.categoryId} onChange={(e) => setForm({ ...form, categoryId: e.target.value })} required sx={{ flex: 1 }}>
              {categories.map((c) => (
                <MenuItem key={c.id} value={c.id}>
                  {c.label}
                </MenuItem>
              ))}
            </TextField>
          </Stack>

          {category && category.attributes.length > 0 && (
            <Stack spacing={1}>
              <Typography variant="subtitle2">{t('catalog.attributes')}</Typography>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                {category.attributes.map((a) =>
                  a.type === 'list' || a.type === 'boolean' ? (
                    <TextField
                      key={a.key}
                      select
                      size="small"
                      label={a.label}
                      required={a.required}
                      value={attributes[a.key] ?? ''}
                      onChange={(e) => setAttributes({ ...attributes, [a.key]: e.target.value })}
                      sx={{ minWidth: 160 }}
                    >
                      {(a.type === 'boolean' ? ['true', 'false'] : a.options).map((o) => (
                        <MenuItem key={o} value={o}>
                          {o === 'true' ? t('catalog.yes') : o === 'false' && a.type === 'boolean' ? t('catalog.no') : o}
                        </MenuItem>
                      ))}
                    </TextField>
                  ) : (
                    <TextField
                      key={a.key}
                      size="small"
                      label={a.label}
                      required={a.required}
                      value={attributes[a.key] ?? ''}
                      onChange={(e) => setAttributes({ ...attributes, [a.key]: e.target.value })}
                    />
                  ),
                )}
              </Stack>
            </Stack>
          )}

          {sizes.length === 0 && (
            <TextField
              size="small"
              label={t('catalog.price')}
              value={form.price}
              onChange={(e) => setForm({ ...form, price: e.target.value })}
              slotProps={{ htmlInput: { inputMode: 'decimal' } }}
              sx={{ maxWidth: 200 }}
            />
          )}
          <Typography variant="subtitle2">{t('catalog.sizes')}</Typography>
          {sizes.map((s, index) => (
            <Stack key={index} direction="row" spacing={1}>
              <TextField size="small" label={t('catalog.sizeName')} value={s.name} onChange={(e) => setSizes(sizes.map((x, i) => (i === index ? { ...x, name: e.target.value } : x)))} />
              <TextField
                size="small"
                label={t('catalog.price')}
                value={s.price}
                onChange={(e) => setSizes(sizes.map((x, i) => (i === index ? { ...x, price: e.target.value } : x)))}
                slotProps={{ htmlInput: { inputMode: 'decimal' } }}
              />
              <Button color="error" onClick={() => setSizes(sizes.filter((_, i) => i !== index))}>
                {t('catalog.remove')}
              </Button>
            </Stack>
          ))}
          <Button size="small" onClick={() => setSizes([...sizes, { id: null, name: '', price: '' }])} sx={{ alignSelf: 'flex-start' }}>
            {t('catalog.addSize')}
          </Button>
          <FormControlLabel control={<Checkbox checked={form.halfAndHalf} onChange={(e) => setForm({ ...form, halfAndHalf: e.target.checked })} />} label={t('catalog.halfAndHalf')} />

          {groups.length > 0 && (
            <Stack>
              <Typography variant="subtitle2">{t('catalog.groups')}</Typography>
              {groups.map((g) => (
                <FormControlLabel
                  key={g.id}
                  control={<Checkbox checked={groupIds.includes(g.id)} onChange={(e) => setGroupIds(e.target.checked ? [...groupIds, g.id] : groupIds.filter((id) => id !== g.id))} />}
                  label={`${g.name} (${t('catalog.groupRange', { min: g.min, max: g.max })})`}
                />
              ))}
            </Stack>
          )}

          <Typography variant="subtitle2">{t('catalog.hours')}</Typography>
          <Stack direction="row" spacing={1}>
            <TextField size="small" type="time" label={t('catalog.from')} value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} slotProps={{ inputLabel: { shrink: true } }} />
            <TextField size="small" type="time" label={t('catalog.to')} value={form.to} onChange={(e) => setForm({ ...form, to: e.target.value })} slotProps={{ inputLabel: { shrink: true } }} />
          </Stack>
          {item ? (
            <ItemPhotos item={item} onChanged={onPhotosChanged} />
          ) : (
            <Typography variant="caption" color="text.secondary">
              {t('catalog.photosAfterSave')}
            </Typography>
          )}
          <Stack direction="row" spacing={1}>
            <Button type="submit" variant="contained" disabled={!form.name || !form.categoryId || !form.sectionId}>
              {t('catalog.save')}
            </Button>
            <Button onClick={onCancel}>{t('catalog.cancel')}</Button>
          </Stack>
        </Stack>
      </CardContent>
    </Card>
  );
}

type OptionRow = { id: string | null; name: string; price: string };

function OptionGroups({ groups, run }: { groups: OptionGroupDto[]; run: (action: () => Promise<unknown>, done?: string) => Promise<boolean> }) {
  const [editing, setEditing] = useState<OptionGroupDto | 'new'>();
  return (
    <Card variant="outlined">
      <CardContent>
        <Stack spacing={1}>
          <Typography variant="h6" component="h3">
            {t('catalog.optionGroups')}
          </Typography>
          {groups.map((g) => (
            <Stack key={g.id} direction="row" alignItems="center" spacing={1}>
              <Typography sx={{ flex: 1 }}>
                {g.name} · {t('catalog.groupRange', { min: g.min, max: g.max })} · {g.options.map((o) => o.name).join(', ')}
              </Typography>
              <Button size="small" onClick={() => setEditing(g)}>
                {t('catalog.editItem')}
              </Button>
            </Stack>
          ))}
          {!editing && (
            <Button variant="outlined" onClick={() => setEditing('new')} sx={{ alignSelf: 'flex-start' }}>
              {t('catalog.newGroup')}
            </Button>
          )}
          {editing && (
            <GroupForm
              key={editing === 'new' ? 'new' : editing.id}
              group={editing === 'new' ? undefined : editing}
              onCancel={() => setEditing(undefined)}
              onSave={async (body, id) => {
                if (await run(() => (id ? updateOptionGroup(id, body) : createOptionGroup(body)), t('catalog.saved'))) setEditing(undefined);
              }}
            />
          )}
        </Stack>
      </CardContent>
    </Card>
  );
}

function GroupForm({
  group,
  onCancel,
  onSave,
}: {
  group?: OptionGroupDto;
  onCancel: () => void;
  onSave: (body: { name: string; min: number; max: number; options: { id: string | null; name: string; priceCents: number; priceBySize: null; active: boolean }[] }, id?: string) => Promise<void>;
}) {
  const [name, setName] = useState(group?.name ?? '');
  const [min, setMin] = useState(String(group?.min ?? 0));
  const [max, setMax] = useState(String(group?.max ?? 1));
  const [options, setOptions] = useState<OptionRow[]>(group?.options.map((o) => ({ id: o.id, name: o.name, price: fromCents(o.priceCents) })) ?? [{ id: null, name: '', price: '0' }]);

  return (
    <Stack
      component="form"
      spacing={1}
      onSubmit={(e: FormEvent) => {
        e.preventDefault();
        void onSave(
          { name, min: Number(min), max: Number(max), options: options.map((o) => ({ id: o.id, name: o.name, priceCents: toCents(o.price), priceBySize: null, active: true })) },
          group?.id,
        );
      }}
    >
      <Stack direction="row" spacing={1}>
        <TextField size="small" label={t('catalog.groupName')} value={name} onChange={(e) => setName(e.target.value)} required sx={{ flex: 1 }} />
        <TextField size="small" type="number" label={t('catalog.min')} value={min} onChange={(e) => setMin(e.target.value)} sx={{ width: 100 }} />
        <TextField size="small" type="number" label={t('catalog.max')} value={max} onChange={(e) => setMax(e.target.value)} sx={{ width: 100 }} />
      </Stack>
      {options.map((o, index) => (
        <Stack key={index} direction="row" spacing={1}>
          <TextField size="small" label={t('catalog.optionName')} value={o.name} onChange={(e) => setOptions(options.map((x, i) => (i === index ? { ...x, name: e.target.value } : x)))} />
          <TextField
            size="small"
            label={t('catalog.optionPrice')}
            value={o.price}
            onChange={(e) => setOptions(options.map((x, i) => (i === index ? { ...x, price: e.target.value } : x)))}
            slotProps={{ htmlInput: { inputMode: 'decimal' } }}
          />
          <Button color="error" onClick={() => setOptions(options.filter((_, i) => i !== index))}>
            {t('catalog.remove')}
          </Button>
        </Stack>
      ))}
      <Button size="small" onClick={() => setOptions([...options, { id: null, name: '', price: '0' }])} sx={{ alignSelf: 'flex-start' }}>
        {t('catalog.addOption')}
      </Button>
      <Stack direction="row" spacing={1}>
        <Button type="submit" variant="contained">
          {t('catalog.save')}
        </Button>
        <Button onClick={onCancel}>{t('catalog.cancel')}</Button>
      </Stack>
    </Stack>
  );
}

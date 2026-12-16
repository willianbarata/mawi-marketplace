'use client';

import { useRef, useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import IconButton from '@mui/material/IconButton';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl, openBlob } from '@mawi-market/api-client';
import {
  adjustCatalogVariantStock,
  createCatalogProduct,
  deactivateCatalogProduct,
  deleteCatalogProduct,
  deleteCatalogProductPhoto,
  downloadProductImportTemplate,
  getListCatalogProductsQueryKey,
  importCatalogProducts,
  publishCatalogProduct,
  updateCatalogProduct,
  uploadCatalogProductPhoto,
  useGetCategoryTree,
  useListCatalogProducts,
  useListSellerPartnerConnections,
  type CategoryNodeDto,
  type ImportProductsResultDto,
  type ProductDto,
  type ProductVariantDto,
  type StoreConnectionDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';

const k = (key: string) => key as MessageKey;

function messageOf(error: unknown): string {
  return error instanceof ApiError ? (error.problem.detail ?? error.message) : t('common.error');
}

function parseReaisToCents(raw: string): number {
  const clean = raw.replace(/R\$/gi, '').trim().replace(/\./g, '').replace(',', '.');
  const num = Number(clean);
  return Number.isFinite(num) && num > 0 ? Math.round(num * 100) : 0;
}

function centsToInput(cents: number | null | undefined): string {
  if (!cents || cents <= 0) return '';
  return (cents / 100).toFixed(2).replace('.', ',');
}

function flattenCategories(nodes: CategoryNodeDto[], prefix = ''): { id: string; label: string }[] {
  const out: { id: string; label: string }[] = [];
  for (const n of nodes) {
    const label = prefix ? `${prefix} › ${n.name}` : n.name;
    out.push({ id: n.id, label });
    if (n.children && n.children.length > 0) {
      out.push(...flattenCategories(n.children as CategoryNodeDto[], label));
    }
  }
  return out;
}

interface VariantFormRow {
  id: string | null;
  sku: string;
  name: string;
  color: string;
  size: string;
  barcode: string;
  price: string;
  promoPrice: string;
  promoStartsAt: string;
  promoEndsAt: string;
  stockOnHand: string;
}

function emptyVariant(): VariantFormRow {
  return {
    id: null,
    sku: '',
    name: 'Padrão',
    color: '',
    size: '',
    barcode: '',
    price: '',
    promoPrice: '',
    promoStartsAt: '',
    promoEndsAt: '',
    stockOnHand: '1',
  };
}

function toLocalDateTime(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** Aba "Produtos" no Portal do Parceiro (SPEC-CAT-002): CRUD varejo, variações/estoque e importação CSV/XLSX. */
export function ProductsTab({
  canEdit,
  myRole,
  onOpenIntegrations,
}: {
  canEdit: boolean;
  myRole: string;
  onOpenIntegrations?: () => void;
}) {
  const queryClient = useQueryClient();
  const productsQuery = useListCatalogProducts();
  const categoriesQuery = useGetCategoryTree({ vertical: 'stores' });
  const connectionsQuery = useListSellerPartnerConnections();
  const products = (productsQuery.data?.data as ProductDto[] | undefined) ?? [];
  const categories = flattenCategories((categoriesQuery.data?.data as CategoryNodeDto[] | undefined) ?? []);
  const connections = (connectionsQuery.data?.data as StoreConnectionDto[] | undefined) ?? [];
  const catalogPartner = connections.find((c) => c.status === 'active' && c.grantedScopes.includes('catalog:write'));
  const stockPartner = connections.find(
    (c) => c.status === 'active' && (c.grantedScopes.includes('catalog:write') || c.grantedScopes.includes('stock:write')),
  );

  const effectiveCanEdit = canEdit && !catalogPartner;
  const canAdjustStock = (canEdit || myRole === 'attendant') && !stockPartner;
  const [editing, setEditing] = useState<ProductDto | 'new' | null>(null);
  const [notice, setNotice] = useState<{ ok: boolean; text: string }>();

  async function refresh() {
    await queryClient.invalidateQueries({ queryKey: getListCatalogProductsQueryKey() });
  }

  async function runAction(action: () => Promise<unknown>, okText?: string) {
    setNotice(undefined);
    try {
      await action();
      await refresh();
      if (okText) setNotice({ ok: true, text: okText });
    } catch (e) {
      setNotice({ ok: false, text: messageOf(e) });
    }
  }

  return (
    <Stack spacing={2.5} data-testid="products-tab">
      <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ xs: 'flex-start', sm: 'center' }} spacing={1}>
        <Box>
          <Typography variant="h6" fontWeight={700}>
            {t('catalog.retail.title')}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t('catalog.retail.help')}
          </Typography>
        </Box>
        {effectiveCanEdit && editing === null && (
          <Button variant="contained" onClick={() => setEditing('new')} data-testid="new-product-btn">
            {t('catalog.retail.newProduct')}
          </Button>
        )}
      </Stack>

      {catalogPartner && (
        <Alert
          severity="info"
          data-testid="catalog-managed-by-partner"
          action={
            onOpenIntegrations ? (
              <Button color="inherit" size="small" onClick={onOpenIntegrations}>
                {t('partners.portal.goToIntegrations')}
              </Button>
            ) : undefined
          }
        >
          {t('partners.portal.catalogReadOnlyBanner', { app: catalogPartner.applicationName })}
        </Alert>
      )}

      {notice && <Alert severity={notice.ok ? 'success' : 'error'}>{notice.text}</Alert>}

      {effectiveCanEdit && <ImportSpreadsheetCard onImported={refresh} />}

      {editing !== null && effectiveCanEdit && (
        <ProductForm
          initial={editing === 'new' ? null : editing}
          categories={categories}
          onCancel={() => setEditing(null)}
          onSaved={async () => {
            setEditing(null);
            await refresh();
            setNotice({ ok: true, text: t('catalog.retail.productSaved') });
          }}
        />
      )}

      {productsQuery.isLoading ? null : products.length === 0 ? (
        <Typography color="text.secondary">{t('catalog.retail.empty')}</Typography>
      ) : (
        <Stack spacing={1.5}>
          {products.map((product) => (
            <ProductCard
              key={product.id}
              product={product}
              canEdit={effectiveCanEdit}
              canAdjustStock={canAdjustStock}
              onEdit={() => setEditing(product)}
              onChanged={refresh}
              onAction={runAction}
            />
          ))}
        </Stack>
      )}
    </Stack>
  );
}

function ProductCard({
  product,
  canEdit,
  canAdjustStock,
  onEdit,
  onChanged,
  onAction,
}: {
  product: ProductDto;
  canEdit: boolean;
  canAdjustStock: boolean;
  onEdit: () => void;
  onChanged: () => Promise<unknown>;
  onAction: (action: () => Promise<unknown>, okText?: string) => Promise<void>;
}) {
  const cover = product.photos[0];
  return (
    <Card variant="outlined" data-testid="product-card">
      <CardContent>
        <Stack spacing={1.5}>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} justifyContent="space-between" alignItems={{ xs: 'flex-start', sm: 'center' }}>
            <Stack direction="row" spacing={1.5} alignItems="center">
              {cover && (
                <Box
                  component="img"
                  src={apiUrl(cover.thumbUrl)}
                  alt={product.name}
                  sx={{ width: 56, height: 56, borderRadius: 1.5, objectFit: 'cover', bgcolor: colors.surface.muted }}
                />
              )}
              <Box>
                <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                  <Typography variant="subtitle1" fontWeight={700}>
                    {product.name}
                  </Typography>
                  <Chip
                    size="small"
                    label={t(k(`catalog.status.${product.status}`))}
                    color={product.status === 'active' ? 'success' : product.status === 'blocked' ? 'error' : 'default'}
                  />
                </Stack>
                <Typography variant="caption" color="text.secondary">
                  {[product.brand, `${product.weightGrams} g · ${product.widthCm}×${product.heightCm}×${product.lengthCm} cm`]
                    .filter(Boolean)
                    .join(' · ')}
                </Typography>
              </Box>
            </Stack>
            {canEdit && (
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                <Button size="small" variant="outlined" onClick={onEdit}>
                  {t('catalog.retail.editProduct')}
                </Button>
                {product.status === 'active' ? (
                  <Button size="small" onClick={() => void onAction(() => deactivateCatalogProduct(product.id))}>
                    {t('catalog.deactivate')}
                  </Button>
                ) : (
                  <Button size="small" variant="contained" onClick={() => void onAction(() => publishCatalogProduct(product.id))}>
                    {t('catalog.publish')}
                  </Button>
                )}
                <Button size="small" color="error" onClick={() => void onAction(() => deleteCatalogProduct(product.id))}>
                  {t('catalog.remove')}
                </Button>
              </Stack>
            )}
          </Stack>

          <Divider />

          <Stack spacing={1}>
            {product.variants.map((variant) => (
              <VariantStockRow
                key={variant.id}
                productId={product.id}
                variant={variant}
                canAdjustStock={canAdjustStock}
                onSaved={() => void onAction(() => Promise.resolve(), t('catalog.retail.stockSaved'))}
                onChanged={onChanged}
              />
            ))}
          </Stack>

          {canEdit && <ProductPhotos product={product} onChanged={onChanged} />}
        </Stack>
      </CardContent>
    </Card>
  );
}

function VariantStockRow({
  productId,
  variant,
  canAdjustStock,
  onSaved,
  onChanged,
}: {
  productId: string;
  variant: ProductVariantDto;
  canAdjustStock: boolean;
  onSaved: () => void;
  onChanged: () => Promise<unknown>;
}) {
  const [stock, setStock] = useState(String(variant.stockOnHand));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function saveStock() {
    setBusy(true);
    setError(undefined);
    try {
      await adjustCatalogVariantStock(productId, variant.id, { stockOnHand: Math.max(0, Number.parseInt(stock, 10) || 0) });
      await onChanged();
      onSaved();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={0.5}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ xs: 'flex-start', sm: 'center' }} justifyContent="space-between">
        <Box>
          <Typography variant="body2" fontWeight={600}>
            {variant.name} · <Typography component="span" variant="caption" color="text.secondary">{variant.sku}</Typography>
          </Typography>
          <Typography variant="caption" color="text.secondary">
            {formatCents(variant.effectivePriceCents)}
            {variant.compareAtPriceCents ? ` (${t('catalog.retail.compareAt', { price: formatCents(variant.compareAtPriceCents) })})` : ''}
            {' · '}
            {variant.availableStock <= 0
              ? t('catalog.retail.outOfStock')
              : t('catalog.retail.stockSummary', { available: variant.availableStock, reserved: variant.stockReserved })}
          </Typography>
        </Box>
        {canAdjustStock && (
          <Stack direction="row" spacing={1} alignItems="center">
            <TextField
              size="small"
              type="number"
              label={t('catalog.retail.stockOnHand')}
              value={stock}
              onChange={(e) => setStock(e.target.value)}
              slotProps={{ htmlInput: { min: 0, 'data-testid': `variant-stock-input-${variant.sku}` } }}
              sx={{ width: 110 }}
            />
            <Button
              size="small"
              variant="outlined"
              disabled={busy}
              data-testid={`variant-stock-save-${variant.sku}`}
              onClick={() => void saveStock()}
            >
              {t('catalog.retail.saveStock')}
            </Button>
          </Stack>
        )}
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

function ProductPhotos({ product, onChanged }: { product: ProductDto; onChanged: () => Promise<unknown> }) {
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await onChanged();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Stack spacing={0.75}>
      <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap alignItems="center">
        {product.photos.map((p, i) => (
          <Stack key={p.id} alignItems="center">
            <Box
              component="img"
              src={apiUrl(p.thumbUrl)}
              alt={i === 0 ? t('catalog.coverPhoto') : t('catalog.photo')}
              sx={{ width: 64, height: 64, objectFit: 'cover', borderRadius: 1.5, border: 1, borderColor: colors.surface.border }}
            />
            <IconButton size="small" disabled={busy} aria-label={t('catalog.removePhoto')} onClick={() => void run(() => deleteCatalogProductPhoto(product.id, p.id))}>
              ✕
            </IconButton>
          </Stack>
        ))}
        <input
          ref={input}
          type="file"
          accept="image/jpeg,image/png,image/webp"
          hidden
          onChange={(e) => {
            const file = e.target.files?.[0];
            e.target.value = '';
            if (file) void run(() => uploadCatalogProductPhoto(product.id, { file }));
          }}
        />
        {product.photos.length < 8 && (
          <Button size="small" variant="text" disabled={busy} onClick={() => input.current?.click()}>
            {t('catalog.addPhoto')}
          </Button>
        )}
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  );
}

function ProductForm({
  initial,
  categories,
  onCancel,
  onSaved,
}: {
  initial: ProductDto | null;
  categories: { id: string; label: string }[];
  onCancel: () => void;
  onSaved: () => Promise<void>;
}) {
  const [categoryId, setCategoryId] = useState(initial?.categoryId ?? categories[0]?.id ?? '');
  const [name, setName] = useState(initial?.name ?? '');
  const [brand, setBrand] = useState(initial?.brand ?? '');
  const [description, setDescription] = useState(initial?.description ?? '');
  const [weightGrams, setWeightGrams] = useState(String(initial?.weightGrams ?? 500));
  const [widthCm, setWidthCm] = useState(String(initial?.widthCm ?? 20));
  const [heightCm, setHeightCm] = useState(String(initial?.heightCm ?? 10));
  const [lengthCm, setLengthCm] = useState(String(initial?.lengthCm ?? 20));
  const [variants, setVariants] = useState<VariantFormRow[]>(
    initial
      ? initial.variants.map((v) => ({
          id: v.id,
          sku: v.sku,
          name: v.name,
          color: v.options.cor ?? '',
          size: v.options.tamanho ?? '',
          barcode: v.barcode ?? '',
          price: centsToInput(v.priceCents),
          promoPrice: centsToInput(v.promoPriceCents),
          promoStartsAt: toLocalDateTime(v.promoStartsAt),
          promoEndsAt: toLocalDateTime(v.promoEndsAt),
          stockOnHand: String(v.stockOnHand),
        }))
      : [emptyVariant()],
  );
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(undefined);
    try {
      const payload = {
        categoryId,
        name,
        description: description || null,
        brand: brand || null,
        weightGrams: Number.parseInt(weightGrams, 10) || 0,
        widthCm: Number.parseInt(widthCm, 10) || 0,
        heightCm: Number.parseInt(heightCm, 10) || 0,
        lengthCm: Number.parseInt(lengthCm, 10) || 0,
        attributes: {},
        variants: variants.map((v) => {
          const options: Record<string, string> = {};
          if (v.color.trim()) options.cor = v.color.trim();
          if (v.size.trim()) options.tamanho = v.size.trim();
          const promoCents = v.promoPrice.trim() ? parseReaisToCents(v.promoPrice) : null;
          return {
            id: v.id,
            sku: v.sku.trim(),
            name: v.name.trim(),
            options,
            barcode: v.barcode.trim() || null,
            priceCents: parseReaisToCents(v.price),
            promoPriceCents: promoCents,
            promoStartsAt: promoCents && v.promoStartsAt ? new Date(v.promoStartsAt).toISOString() : null,
            promoEndsAt: promoCents && v.promoEndsAt ? new Date(v.promoEndsAt).toISOString() : null,
            stockOnHand: Math.max(0, Number.parseInt(v.stockOnHand, 10) || 0),
            active: true,
          };
        }),
      };

      if (initial) {
        await updateCatalogProduct(initial.id, payload);
      } else {
        await createCatalogProduct(payload);
      }
      await onSaved();
    } catch (err) {
      setError(messageOf(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined" data-testid="product-form">
      <CardContent>
        <Stack component="form" onSubmit={submit} spacing={1.5}>
          <Typography variant="subtitle1" fontWeight={700}>
            {initial ? t('catalog.retail.editProduct') : t('catalog.retail.newProduct')}
          </Typography>
          <TextField
            select
            size="small"
            label={t('catalog.category')}
            value={categoryId}
            onChange={(e) => setCategoryId(e.target.value)}
            data-testid="product-category"
            required
          >
            {categories.map((c) => (
              <MenuItem key={c.id} value={c.id}>
                {c.label}
              </MenuItem>
            ))}
          </TextField>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
            <TextField
              size="small"
              label={t('catalog.name')}
              value={name}
              onChange={(e) => setName(e.target.value)}
              fullWidth
              required
              slotProps={{ htmlInput: { 'data-testid': 'product-name' } }}
            />
            <TextField size="small" label={t('catalog.retail.brand')} value={brand} onChange={(e) => setBrand(e.target.value)} fullWidth />
          </Stack>
          <TextField
            size="small"
            label={t('catalog.description')}
            value={description}
            onChange={(e) => setDescription(e.target.value)}
            multiline
            minRows={2}
          />
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', sm: 'repeat(4, 1fr)' }, gap: 1 }}>
            <TextField size="small" type="number" label={t('catalog.retail.weightGrams')} value={weightGrams} onChange={(e) => setWeightGrams(e.target.value)} />
            <TextField size="small" type="number" label={t('catalog.retail.widthCm')} value={widthCm} onChange={(e) => setWidthCm(e.target.value)} />
            <TextField size="small" type="number" label={t('catalog.retail.heightCm')} value={heightCm} onChange={(e) => setHeightCm(e.target.value)} />
            <TextField size="small" type="number" label={t('catalog.retail.lengthCm')} value={lengthCm} onChange={(e) => setLengthCm(e.target.value)} />
          </Box>

          <Divider />
          <Typography variant="subtitle2" fontWeight={700}>
            {t('catalog.retail.variants')}
          </Typography>
          {variants.map((row, idx) => (
            <Box key={idx} sx={{ p: 1.5, borderRadius: 1.5, border: 1, borderColor: colors.surface.border }}>
              <Stack spacing={1}>
                <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', sm: 'repeat(4, 1fr)' }, gap: 1 }}>
                  <TextField
                    size="small"
                    label={t('catalog.retail.sku')}
                    value={row.sku}
                    onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, sku: e.target.value } : v)))}
                    required
                    slotProps={{ htmlInput: { 'data-testid': `variant-sku-${idx}` } }}
                  />
                  <TextField
                    size="small"
                    label={t('catalog.retail.variantName')}
                    value={row.name}
                    onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, name: e.target.value } : v)))}
                    required
                    slotProps={{ htmlInput: { 'data-testid': `variant-name-${idx}` } }}
                  />
                  <TextField
                    size="small"
                    label={t('catalog.price')}
                    value={row.price}
                    onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, price: e.target.value } : v)))}
                    required
                    slotProps={{ htmlInput: { 'data-testid': `variant-price-${idx}` } }}
                  />
                  <TextField
                    size="small"
                    type="number"
                    label={t('catalog.retail.stockOnHand')}
                    value={row.stockOnHand}
                    onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, stockOnHand: e.target.value } : v)))}
                    required
                    slotProps={{ htmlInput: { min: 0, 'data-testid': `variant-stock-${idx}` } }}
                  />
                </Box>
                <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr 1fr', sm: 'repeat(3, 1fr)' }, gap: 1 }}>
                  <TextField size="small" label={t('catalog.retail.color')} value={row.color} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, color: e.target.value } : v)))} />
                  <TextField size="small" label={t('catalog.retail.size')} value={row.size} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, size: e.target.value } : v)))} />
                  <TextField size="small" label={t('catalog.retail.barcode')} value={row.barcode} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, barcode: e.target.value } : v)))} />
                </Box>
                <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(3, 1fr)' }, gap: 1 }}>
                  <TextField size="small" label={t('catalog.retail.promoPrice')} value={row.promoPrice} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, promoPrice: e.target.value } : v)))} />
                  <TextField size="small" type="datetime-local" label={t('catalog.retail.promoStartsAt')} value={row.promoStartsAt} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, promoStartsAt: e.target.value } : v)))} slotProps={{ inputLabel: { shrink: true } }} />
                  <TextField size="small" type="datetime-local" label={t('catalog.retail.promoEndsAt')} value={row.promoEndsAt} onChange={(e) => setVariants((list) => list.map((v, i) => (i === idx ? { ...v, promoEndsAt: e.target.value } : v)))} slotProps={{ inputLabel: { shrink: true } }} />
                </Box>
                {variants.length > 1 && (
                  <Button size="small" color="error" sx={{ alignSelf: 'flex-start' }} onClick={() => setVariants((list) => list.filter((_, i) => i !== idx))}>
                    {t('catalog.retail.removeVariant')}
                  </Button>
                )}
              </Stack>
            </Box>
          ))}
          <Button size="small" variant="outlined" sx={{ alignSelf: 'flex-start' }} data-testid="add-variant-btn" onClick={() => setVariants((list) => [...list, emptyVariant()])}>
            {t('catalog.retail.addVariant')}
          </Button>

          {error && <Alert severity="error">{error}</Alert>}
          <Stack direction="row" spacing={1}>
            <Button type="submit" variant="contained" disabled={busy} data-testid="save-product-btn">
              {t('catalog.save')}
            </Button>
            <Button variant="outlined" disabled={busy} onClick={onCancel}>
              {t('catalog.cancel')}
            </Button>
          </Stack>
        </Stack>
      </CardContent>
    </Card>
  );
}

function ImportSpreadsheetCard({ onImported }: { onImported: () => Promise<unknown> }) {
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [report, setReport] = useState<ImportProductsResultDto>();

  async function download(format: 'csv' | 'xlsx') {
    setError(undefined);
    try {
      const res = await downloadProductImportTemplate({ format });
      openBlob(res.data as unknown as Blob, format === 'xlsx' ? 'modelo-produtos-mawi.xlsx' : 'modelo-produtos-mawi.csv');
    } catch (e) {
      setError(messageOf(e));
    }
  }

  async function upload(file: File) {
    setBusy(true);
    setError(undefined);
    setReport(undefined);
    try {
      const res = await importCatalogProducts({ file });
      setReport(res.data as ImportProductsResultDto);
      await onImported();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined" data-testid="import-card">
      <CardContent>
        <Stack spacing={1.5}>
          <Box>
            <Typography variant="subtitle1" fontWeight={700}>
              {t('catalog.retail.import.title')}
            </Typography>
            <Typography variant="caption" color="text.secondary">
              {t('catalog.retail.import.help')}
            </Typography>
          </Box>
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            <Button size="small" variant="outlined" data-testid="import-download-csv" onClick={() => void download('csv')}>
              {t('catalog.retail.import.downloadCsv')}
            </Button>
            <Button size="small" variant="outlined" data-testid="import-download-xlsx" onClick={() => void download('xlsx')}>
              {t('catalog.retail.import.downloadXlsx')}
            </Button>
            <input
              ref={input}
              type="file"
              accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
              hidden
              data-testid="import-file-input"
              onChange={(e) => {
                const file = e.target.files?.[0];
                e.target.value = '';
                if (file) void upload(file);
              }}
            />
            <Button size="small" variant="contained" disabled={busy} data-testid="import-upload-btn" onClick={() => input.current?.click()}>
              {busy ? t('catalog.retail.import.importing') : t('catalog.retail.import.upload')}
            </Button>
          </Stack>
          {error && <Alert severity="error">{error}</Alert>}
          {report && (
            <Stack spacing={1}>
              <Alert severity={report.failed > 0 ? 'warning' : 'success'} data-testid="import-summary">
                {t('catalog.retail.import.summary', {
                  total: report.totalRows,
                  created: report.created,
                  updated: report.updated,
                  failed: report.failed,
                })}
              </Alert>
              {report.errors.length > 0 && (
                <Stack spacing={0.5}>
                  {report.errors.map((err, i) => (
                    <Typography key={i} variant="caption" color="error" data-testid="import-error-row">
                      {t('catalog.retail.import.lineError', {
                        line: err.lineNumber,
                        sku: err.sku || t('catalog.retail.import.noSku'),
                        message: err.message,
                      })}
                    </Typography>
                  ))}
                </Stack>
              )}
            </Stack>
          )}
        </Stack>
      </CardContent>
    </Card>
  );
}

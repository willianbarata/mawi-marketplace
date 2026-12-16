export const SITE_URL = (process.env.NEXT_PUBLIC_SITE_URL ?? 'http://localhost:3100').replace(/\/$/, '');
export const SERVER_API_URL = (process.env.MARKET_API_URL ?? process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180').replace(/\/$/, '');
export const PUBLIC_API_URL = (process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180').replace(/\/$/, '');

export interface PublicStoreStatus {
  state: string;
  until: string | null;
}

export interface PublicSellerCard {
  slug: string;
  tradeName: string;
  district: string | null;
  city: string | null;
  state: string | null;
  status: PublicStoreStatus;
  logoUrl?: string | null;
  logoThumbUrl?: string | null;
  coverUrl?: string | null;
  coverThumbUrl?: string | null;
}

export interface PublicSellerDetail {
  slug: string;
  tradeName: string;
  legalName: string;
  cnpj: string;
  publicPhone: string | null;
  district: string | null;
  city: string | null;
  state: string | null;
  status: PublicStoreStatus;
  logoUrl?: string | null;
  logoThumbUrl?: string | null;
  coverUrl?: string | null;
  coverThumbUrl?: string | null;
}

export interface PublicMenuPhoto {
  id: string;
  url: string;
  thumbUrl: string;
}

export interface PublicMenuSize {
  id: string;
  name: string;
  priceCents: number;
}

export interface PublicMenuOption {
  id: string;
  name: string;
  priceCents: number;
  priceBySize?: Record<string, number> | null;
}

export interface PublicMenuOptionGroup {
  id: string;
  name: string;
  min: number;
  max: number;
  options: PublicMenuOption[];
}

export interface PublicMenuItem {
  id: string;
  name: string;
  description: string | null;
  priceCents: number;
  soldOut: boolean;
  available: boolean;
  allowsHalfAndHalf: boolean;
  availableFrom: string | null;
  availableTo: string | null;
  sizes: PublicMenuSize[];
  optionGroups: PublicMenuOptionGroup[];
  photos: PublicMenuPhoto[];
}

export interface PublicMenuSection {
  id: string;
  name: string;
  items: PublicMenuItem[];
}

export interface PublicMenuData {
  sellerSlug: string;
  tradeName: string;
  status: PublicStoreStatus;
  sections: PublicMenuSection[];
}

export interface PublicProductVariant {
  id: string;
  sku: string;
  name: string;
  options: Record<string, string>;
  priceCents: number;
  compareAtPriceCents: number | null;
  availableStock: number;
  available: boolean;
  soldOut: boolean;
}

export interface PublicProduct {
  id: string;
  categoryId: string;
  name: string;
  slug: string;
  description: string | null;
  brand: string | null;
  weightGrams: number;
  widthCm: number;
  heightCm: number;
  lengthCm: number;
  attributes: Record<string, string>;
  photos: PublicMenuPhoto[];
  minPriceCents: number;
  available: boolean;
  soldOut: boolean;
  variants: PublicProductVariant[];
}

export interface PublicProductsData {
  sellerSlug: string;
  tradeName: string;
  status: PublicStoreStatus;
  products: PublicProduct[];
  logoUrl?: string | null;
  logoThumbUrl?: string | null;
  coverUrl?: string | null;
  coverThumbUrl?: string | null;
}

export interface PublicReviewItem {
  id: string;
  authorFirstName: string | null;
  rating: number;
  tags: string[];
  comment: string | null;
  answerText: string | null;
  answeredAt: string | null;
  submittedAt: string;
}

export interface PublicReviewsData {
  summary: { average: number | null; reviewCount: number; isNew: boolean };
  items: PublicReviewItem[];
  page: number;
  pageSize: number;
  total: number;
}

async function getJson<T>(path: string): Promise<T | null> {
  try {
    const resp = await fetch(`${SERVER_API_URL}${path}`, {
      headers: { Accept: 'application/json' },
      cache: 'no-store',
    });
    if (!resp.ok) return null;
    return (await resp.json()) as T;
  } catch {
    return null;
  }
}

export async function fetchPublicSellers(city?: string, state?: string): Promise<PublicSellerCard[]> {
  const params = new URLSearchParams();
  if (city) params.set('city', city);
  if (state) params.set('state', state);
  const qs = params.toString();
  const data = await getJson<PublicSellerCard[]>(qs ? `/api/v1/public/sellers?${qs}` : '/api/v1/public/sellers');
  return data ?? [];
}

export async function fetchPublicSeller(slug: string): Promise<PublicSellerDetail | null> {
  return getJson<PublicSellerDetail>(`/api/v1/public/sellers/${encodeURIComponent(slug)}`);
}

export async function fetchPublicMenu(slug: string): Promise<PublicMenuData | null> {
  return getJson<PublicMenuData>(`/api/v1/public/sellers/${encodeURIComponent(slug)}/menu`);
}

export async function fetchPublicProducts(slug: string): Promise<PublicProductsData | null> {
  return getJson<PublicProductsData>(`/api/v1/public/sellers/${encodeURIComponent(slug)}/products`);
}

export async function fetchPublicReviews(slug: string): Promise<PublicReviewsData | null> {
  return getJson<PublicReviewsData>(`/api/v1/public/sellers/${encodeURIComponent(slug)}/reviews?page=1&pageSize=10`);
}

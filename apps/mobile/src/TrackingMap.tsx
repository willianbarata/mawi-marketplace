import { Image, Text, View } from 'react-native';
import { colors } from '@mawi-market/tokens';
import { t } from '@mawi-market/i18n';

const TILE = 256;
const ZOOM = 16;

/** Posição em pixels do "mundo" Web Mercator no zoom dado. */
function project(lat: number, lng: number, zoom: number) {
  const scale = TILE * 2 ** zoom;
  const sin = Math.sin((lat * Math.PI) / 180);
  return { x: ((lng + 180) / 360) * scale, y: (0.5 - Math.log((1 + sin) / (1 - sin)) / (4 * Math.PI)) * scale };
}

/**
 * Mapa do rastreio (SPEC-DLV-001 §7) sem biblioteca nativa: mosaico de tiles com o pino do entregador no centro.
 * Provisório até o ADR-004 (provedor de mapas) ser decidido; o endereço dos tiles vem de EXPO_PUBLIC_MAP_TILES.
 */
export function TrackingMap({ latitude, longitude, width = 320, height = 200 }: { latitude: number; longitude: number; width?: number; height?: number }) {
  const template = process.env.EXPO_PUBLIC_MAP_TILES ?? 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
  const center = project(latitude, longitude, ZOOM);
  const left = center.x - width / 2;
  const top = center.y - height / 2;
  const tiles: { x: number; y: number }[] = [];
  for (let x = Math.floor(left / TILE); x <= Math.floor((left + width) / TILE); x++) {
    for (let y = Math.floor(top / TILE); y <= Math.floor((top + height) / TILE); y++) tiles.push({ x, y });
  }

  return (
    <View
      style={{ width, height, overflow: 'hidden', borderRadius: 12, backgroundColor: colors.surface.muted, alignSelf: 'center' }}
      accessibilityLabel={t('myOrders.mapLabel')}
      testID="tracking-map"
    >
      {tiles.map((tile) => (
        <Image
          key={`${tile.x}-${tile.y}`}
          source={{ uri: template.replace('{z}', String(ZOOM)).replace('{x}', String(tile.x)).replace('{y}', String(tile.y)) }}
          style={{ position: 'absolute', width: TILE, height: TILE, left: tile.x * TILE - left, top: tile.y * TILE - top }}
        />
      ))}
      <View
        style={{
          position: 'absolute',
          left: width / 2 - 9,
          top: height / 2 - 9,
          width: 18,
          height: 18,
          borderRadius: 9,
          backgroundColor: colors.vertical.delivery,
          borderWidth: 3,
          borderColor: colors.text.inverse,
        }}
        testID="courier-pin"
      />
      <Text style={{ position: 'absolute', right: 4, bottom: 2, fontSize: 10, color: colors.text.secondary, backgroundColor: colors.surface.paper, paddingHorizontal: 3 }}>
        © OpenStreetMap
      </Text>
    </View>
  );
}

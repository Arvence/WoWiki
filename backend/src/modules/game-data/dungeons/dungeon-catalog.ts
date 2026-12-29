import { Dungeon } from './models/dungeon.model'

export function parseDungeonCatalog(input: unknown): Dungeon[] {
  if (!Array.isArray(input) || input.length === 0) throw new Error('Expected a non-empty dungeon catalog array.')
  const seen = new Set<number>()
  return input.map((value: Partial<Dungeon>, index) => {
    const provenance = value?.provenance
    const levelRange = typeof value?.levelRange === 'string' ? /^(\d{1,2})-(\d{1,2})$/.exec(value.levelRange) : null
    if (!provenance || provenance.edition !== 'classic-era' || !Number.isSafeInteger(provenance.mapId) || provenance.mapId <= 0
      || seen.has(provenance.mapId) || !isHttps(provenance.sourceUrl) || !isText(value.name) || !isText(value.location)
      || !isText(value.description) || !levelRange || +levelRange[1] < 1 || +levelRange[2] > 60 || +levelRange[1] > +levelRange[2]
      || typeof value.playerLimit !== 'number' || !Number.isSafeInteger(value.playerLimit) || value.playerLimit <= 0
      || !Array.isArray(value.bosses) || value.bosses.length === 0 || !value.bosses.every(isText)) {
      throw new Error(`Invalid Classic Era dungeon at catalog entry ${index + 1}.`)
    }
    seen.add(provenance.mapId)
    return {
      id: `classic-era-map-${provenance.mapId}`,
      name: value.name.trim(),
      location: value.location.trim(),
      levelRange: levelRange[0],
      playerLimit: value.playerLimit,
      bosses: value.bosses.map((boss) => boss.trim()),
      description: value.description.trim(),
      provenance: { edition: provenance.edition, mapId: provenance.mapId, sourceUrl: provenance.sourceUrl },
    }
  })
}

function isText(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function isHttps(value: unknown): boolean {
  return typeof value === 'string' && URL.canParse(value) && new URL(value).protocol === 'https:'
}

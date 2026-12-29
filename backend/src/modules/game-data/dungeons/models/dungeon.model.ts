export class Dungeon {
  id!: string
  name!: string
  location!: string
  levelRange!: string
  playerLimit!: number
  bosses!: string[]
  description!: string
  provenance?: { edition: 'classic-era'; mapId: number; sourceUrl: string }
}

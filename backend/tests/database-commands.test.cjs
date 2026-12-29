const assert = require('node:assert/strict')
const { execFileSync } = require('node:child_process')
const { existsSync, mkdtempSync, rmSync, writeFileSync } = require('node:fs')
const { tmpdir } = require('node:os')
const { join, resolve } = require('node:path')
const { DatabaseSync } = require('node:sqlite')
const test = require('node:test')

const backendRoot = resolve(__dirname, '..')

test('demo data can be installed and the active database can be cleared', () => {
  const temporaryDirectory = mkdtempSync(join(tmpdir(), 'wowiki-database-command-'))
  const databasePath = join(temporaryDirectory, 'active.db')
  const environment = { ...process.env, BACKEND_DATABASE_PATH: databasePath }

  try {
    writeFileSync(databasePath, 'old local data')
    execFileSync(process.execPath, ['dist/common/database/database.cli.js', 'demo'], { cwd: backendRoot, env: environment })

    const database = new DatabaseSync(databasePath, { readOnly: true })
    const recordCount = database.prepare('SELECT COUNT(*) AS count FROM entities').get().count
    database.close()
    assert.equal(recordCount, 27)

    writeFileSync(`${databasePath}-shm`, '')
    writeFileSync(`${databasePath}-wal`, '')
    execFileSync(process.execPath, ['dist/common/database/database.cli.js', 'clear'], { cwd: backendRoot, env: environment })

    assert.equal(existsSync(databasePath), false)
    assert.equal(existsSync(`${databasePath}-shm`), false)
    assert.equal(existsSync(`${databasePath}-wal`), false)
  } finally {
    rmSync(temporaryDirectory, { recursive: true, force: true })
  }
})

test('dungeon catalog import is repeatable and preserves local records', () => {
  const temporaryDirectory = mkdtempSync(join(tmpdir(), 'wowiki-dungeon-import-'))
  const databasePath = join(temporaryDirectory, 'active.db')
  const environment = { ...process.env, BACKEND_DATABASE_PATH: databasePath }
  const runImport = (path) => execFileSync(process.execPath, ['dist/common/database/database.cli.js', 'import-dungeons', path], {
    cwd: backendRoot,
    env: environment,
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'],
  })

  try {
    const invalidPath = join(temporaryDirectory, 'wrong-edition.json')
    writeFileSync(invalidPath, JSON.stringify([{ provenance: { edition: 'retail' } }]))
    assert.throws(() => runImport(invalidPath), /Invalid Classic Era dungeon/)
    assert.equal(existsSync(databasePath), false)

    const catalogPath = 'Data/catalog/classic-era-dungeons.json'
    assert.match(runImport(catalogPath), /Imported 1 Classic Era dungeon/)
    const database = new DatabaseSync(databasePath)
    try {
      const getDungeon = database.prepare("SELECT data FROM entities WHERE collection = 'dungeons' AND id = ?")
      const id = 'classic-era-map-389'
      const record = JSON.parse(getDungeon.get(id).data)
      assert.equal(record.provenance.edition, 'classic-era')
      assert.equal(record.provenance.mapId, 389)
      database.prepare("UPDATE entities SET data = ? WHERE collection = 'dungeons' AND id = ?")
        .run(JSON.stringify({ ...record, description: 'Edited in WoWiki' }), id)

      assert.match(runImport(catalogPath), /Imported 0 Classic Era dungeon/)
      assert.equal(JSON.parse(getDungeon.get(id).data).description, 'Edited in WoWiki')
      assert.equal(JSON.parse(getDungeon.get('1').data).name, 'The Deadmines')
    } finally {
      database.close()
    }
  } finally {
    rmSync(temporaryDirectory, { recursive: true, force: true })
  }
})

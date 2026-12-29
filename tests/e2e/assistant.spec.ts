import { expect, test, type Page } from '@playwright/test'

const mode = process.env.WOWIKI_E2E_ASSISTANT
const resourceQuestion = 'What resource does Warrior use?'
const answerTimeout = 65_000

for (const viewport of [{ width: 1440, height: 1000 }, { width: 390, height: 844 }]) {
  test.describe(`class assistant at ${viewport.width}px`, () => {
    test.use({ viewport })
    test.skip(mode === 'offline' || mode === 'model-offline', 'This journey needs an available assistant and model.')

    test('answers a class question and navigates to the exact cited record', async ({ page }) => {
      test.setTimeout(145_000)
      let requests = 0
      const pageErrors: string[] = []
      page.on('pageerror', (error) => pageErrors.push(error.message))
      page.on('request', (request) => {
        if (new URL(request.url()).pathname.startsWith('/api/assistant/')) requests++
      })
      await page.goto('/database')
      const collections = page.getByRole('navigation', { name: 'Game database collections' })
      const chat = page.getByRole('region', { name: 'WoWiki AI Assistant' })
      const examples = chat.getByRole('list', { name: 'Example questions' })
      const entries = collections.locator('section')
      await expect(entries).toHaveCount(6)
      await expect(chat.getByLabel('Your question')).toBeVisible()
      await expect(examples).toBeVisible()
      const navBox = (await collections.boundingBox())!
      const chatBox = (await chat.boundingBox())!
      if (viewport.width >= 1280) {
        const first = (await entries.nth(0).boundingBox())!
        const second = (await entries.nth(1).boundingBox())!
        const third = (await entries.nth(2).boundingBox())!
        expect(second.x).toBeGreaterThan(first.x)
        expect(third.x).toBe(first.x)
        expect(third.y).toBeGreaterThan(first.y)
        expect(chatBox.x).toBeGreaterThan(navBox.x + navBox.width)
        expect(chatBox.y).toBe(navBox.y)
        expect(chatBox.height).toBe(navBox.height)
      } else {
        expect(chatBox.y).toBeGreaterThan(navBox.y + navBox.height)
      }
      expect(requests).toBe(0)

      const answered = await ask(page, resourceQuestion)
      expect(answered).toMatchObject({ status: 'answered', answer: 'Warrior uses Rage.', sources: [{ id: 'classes:1', fields: ['resource'] }] })
      await expect(examples).toHaveCount(0)
      const source = page.getByRole('link', { name: 'Warrior Resource' })
      await expect(source).toHaveAttribute('href', '/database/classes?record=1')
      await source.focus()
      await page.keyboard.press('Enter')
      await expect(page).toHaveURL(/\?record=1$/)
      await expectWarrior(page)
      await expect(chat).toHaveCount(0)
      await page.goBack()
      await expect(page).toHaveURL(/\/database$/)
      await expect(chat).toBeVisible()
      await page.goForward()
      await expectWarrior(page)
      await page.reload()
      await expectWarrior(page)

      await page.goto('/database')
      if (mode === 'real' && viewport.width >= 1280) {
        const paraphrase = await ask(page, "What fuels a Paladin's abilities?")
        expect(paraphrase).toMatchObject({ status: 'answered', answer: 'Paladin uses Mana.', sources: [{ id: 'classes:4', fields: ['resource'] }] })
        const comparison = await ask(page, 'What resources do Paladin and Warrior use?')
        expect(comparison.status).toBe('answered')
        expect(comparison.answer.split('\n').sort()).toEqual(['Paladin uses Mana.', 'Warrior uses Rage.'])
        expect(comparison.sources).toHaveLength(2)
        expect(comparison.sources).toEqual(expect.arrayContaining([
          expect.objectContaining({ id: 'classes:4', fields: ['resource'] }),
          expect.objectContaining({ id: 'classes:1', fields: ['resource'] }),
        ]))
      }
      if (mode === 'real') {
        const clarification = await ask(page, 'How does Paladin compare?')
        expect(clarification).toMatchObject({ status: 'needs_clarification', answer: 'Which class would you like to compare it with?', sources: [] })
        await expect(chat.getByText('Include the missing detail in a new, standalone question.')).toBeVisible()
      }
      const insufficient = await ask(page, 'What level unlocks plate armor for Warrior?')
      expect(insufficient).toMatchObject({ status: 'insufficient_evidence', answer: "I don't have that info in the class records.", sources: [] })
      await expect(page.getByRole('link', { name: 'Browse classes', exact: true })).toBeVisible()
      expect(await page.locator('html').evaluate((element) => element.scrollWidth)).toBeLessThanOrEqual(viewport.width)

      await page.goto('/database/classes?record=missing-id')
      await expect(page.getByRole('heading', { name: 'Class record unavailable' })).toBeFocused()
      await page.getByRole('link', { name: 'Browse all classes' }).click()
      await expect(page).toHaveURL(/\/database\/classes$/)
      await expect(page.getByRole('heading', { name: 'Warrior', exact: true })).toBeVisible()
      await page.getByRole('tab', { name: /Dungeons/ }).click()
      await expect(page.getByRole('heading', { name: 'Deadmines', exact: false })).toBeVisible()
      await expect(chat).toHaveCount(0)
      expect(pageErrors).toEqual([])
    })
  })
}

test('answers dungeon questions and opens the cited dungeon record', async ({ page }) => {
  test.skip(mode !== 'fixture' && mode !== 'real', 'This journey needs an available assistant and model.')
  test.setTimeout(100_000)
  await page.goto('/database')
  const clarification = await ask(page, 'What level is this dungeon?')
  expect(clarification).toMatchObject({ status: 'needs_clarification', sources: [] })
  const insufficient = await ask(page, 'What is the minimum level for Deadmines?')
  expect(insufficient).toMatchObject({ status: 'insufficient_evidence', sources: [] })
  const answered = await ask(page, 'What level is Deadmines, and which bosses are there?')
  expect(answered).toMatchObject({ status: 'answered', sources: [{ id: 'dungeons:1', href: '/database/dungeons?record=1' }] })
  expect(answered.answer).toContain('18-23')
  expect(answered.answer).toContain('Edwin VanCleef')
  await page.getByRole('link', { name: /The Deadmines/ }).click()
  await expect(page).toHaveURL(/\/database\/dungeons\?record=1$/)
  const record = page.getByRole('article', { name: 'The Deadmines' })
  await expect(record.getByRole('heading', { name: 'The Deadmines' })).toBeFocused()
  await expect(record.getByText(/Edwin VanCleef/)).toBeVisible()
})

test('answers leveling and item questions from the Classic Era catalog', async ({ page }) => {
  test.skip(mode !== 'fixture' && mode !== 'real', 'This journey needs the Assistant stack.')
  test.setTimeout(60_000)
  await page.goto('/database')

  const missing = await ask(page, 'What should I do at level 35?')
  expect(missing).toMatchObject({ status: 'needs_clarification', sources: [] })
  expect(missing.answer).toContain('Alliance or Horde')

  const horde = await ask(page, 'Where should I quest at level 35 as Horde?')
  expect(horde.status).toBe('answered')
  expect(horde.answer).toContain('Desolace')
  expect(horde.answer).toContain('Hunt for Yenniku')
  expect(horde.answer).not.toContain('Bookie Herod')
  await page.getByRole('link', { name: /Hunt for Yenniku/ }).click()
  const quest = page.getByRole('article', { name: 'Hunt for Yenniku' })
  await expect(quest.getByRole('heading')).toBeFocused()
  await expect(quest.getByText('Nimboya', { exact: true })).toBeVisible()

  await page.goto('/database')
  const alliance = await ask(page, 'Where should I quest at level 35 as Alliance?')
  expect(alliance.answer).toContain('Bookie Herod')
  expect(alliance.answer).not.toContain('Hunt for Yenniku')
  const unknown = await ask(page, 'Where should I quest at level 60 as Horde?')
  expect(unknown).toMatchObject({ status: 'insufficient_evidence', sources: [] })

  const reward = await ask(page, 'Which quest gives Staff of Westfall?')
  expect(reward.sources.map((source: { id: string }) => source.id)).toEqual(['items:classic-era-item-2042', 'quests:classic-era-quest-166'])
  await page.getByRole('link', { name: /The Defias Brotherhood/ }).click()
  await page.getByRole('article', { name: 'The Defias Brotherhood' }).getByRole('link', { name: 'Staff of Westfall' }).click()
  await expect(page.getByRole('article', { name: 'Staff of Westfall' }).getByRole('heading')).toBeFocused()

  await page.goto('/database')
  const drop = await ask(page, 'Where is Deadmines and what loot drops there?')
  expect(drop.answer).toContain('Edwin VanCleef')
  expect(drop.answer).toContain('Westfall')
  expect(drop.sources.map((source: { id: string }) => source.id)).toEqual(['items:classic-era-item-5191', 'dungeons:1'])
  const craft = await ask(page, 'How do I craft Heavy Bronze Mace?')
  expect(craft.answer).toContain('Blacksmithing (130)')
  expect(craft.answer).toContain('8 × Bronze Bar')
  await page.getByRole('link', { name: /Heavy Bronze Mace/ }).click()
  await expect(page.getByRole('article', { name: 'Heavy Bronze Mace' }).getByText(/8 × Bronze Bar/)).toBeVisible()
})

test('keeps class browsing available when the assistant or model is offline', async ({ page }) => {
  test.skip(mode !== 'offline' && mode !== 'model-offline', 'This journey needs an unavailable assistant or model.')
  await page.goto('/database/classes?record=1')
  await expectWarrior(page)
  await page.goto('/database')
  await expect(page.getByRole('navigation', { name: 'Game database collections' })).toBeVisible()
  const question = page.getByLabel('Your question')
  await question.fill(resourceQuestion)
  const response = page.waitForResponse((entry) => new URL(entry.url()).pathname === '/api/assistant/ask')
  await page.getByRole('button', { name: 'Send', exact: true }).click()
  expect((await response).status()).toBe(mode === 'offline' ? 502 : 503)
  await expect(page.getByText('The assistant is temporarily unavailable.', { exact: false })).toBeVisible()
  await expect(question).toHaveValue(resourceQuestion)
  await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible()
  const collections = page.getByRole('navigation', { name: 'Game database collections' })
  await collections.getByRole('region', { name: 'Classes' }).getByRole('link', { name: /View all/ }).click()
  await expect(page).toHaveURL(/\/database\/classes$/)
  await expect(page.getByRole('heading', { name: 'Warrior', exact: true })).toBeVisible()
})

test('opens every class source directly against the live public records', async ({ page }) => {
  test.skip(mode !== 'real', 'The real demo verifies every source destination against its seeded records.')
  const response = await page.request.get('/api/classes')
  expect(response.ok()).toBeTruthy()
  const classes: Array<{ id: string; name: string; resource: string }> = await response.json()
  expect(classes).toHaveLength(9)
  for (const record of classes) {
    await page.goto(`/database/classes?record=${encodeURIComponent(record.id)}`)
    const current = page.getByRole('article', { name: record.name, exact: true })
    await expect(current).toHaveAttribute('aria-current', 'true')
    await expect(current.getByRole('heading', { name: record.name, exact: true })).toBeFocused()
    await expect(current.getByText(record.resource, { exact: true })).toBeVisible()
  }
})

async function ask(page: Page, question: string) {
  const input = page.getByLabel('Your question')
  await input.fill(question)
  const pending = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/assistant/ask', { timeout: answerTimeout })
  const start = performance.now()
  await input.press('Enter')
  const response = await pending
  expect(response.ok()).toBeTruthy()
  const reply = await response.json()
  await expect(page.getByText(reply.answer, { exact: true })).toBeVisible()
  if (mode === 'real') console.log(`${reply.status} | ${reply.sources.map((source: { id: string }) => source.id).join(', ') || 'no sources'} | ${Math.round(performance.now() - start)} ms`)
  return reply
}

async function expectWarrior(page: Page) {
  const record = page.getByRole('article', { name: 'Warrior' })
  await expect(record).toHaveAttribute('aria-current', 'true')
  await expect(record.getByRole('heading', { name: 'Warrior' })).toBeFocused()
  await expect(record.getByText('Rage', { exact: true })).toBeVisible()
  await expect(record.getByText(/deal devastating physical damage/)).toBeVisible()
}

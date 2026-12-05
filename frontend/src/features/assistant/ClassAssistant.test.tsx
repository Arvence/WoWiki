// @vitest-environment jsdom

import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { HttpError } from '../../shared/api/http'
import { askAssistant, type AssistantReply } from './assistantService'
import ClassAssistant from './ClassAssistant'

vi.mock('./assistantService', async (importOriginal) => ({ ...await importOriginal<typeof import('./assistantService')>(), askAssistant: vi.fn() }))

const question = 'What resource does Warrior use?'
const answer: AssistantReply = {
  status: 'answered',
  answer: 'Warrior lists Rage as its resource.',
  sources: [{ id: 'classes:1', title: 'Warrior', fields: ['resource'], href: '/database/classes?record=1' }],
}

let container: HTMLDivElement
let root: Root

beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  container = document.createElement('div')
  document.body.append(container)
  root = createRoot(container)
})

afterEach(async () => {
  await act(async () => root.unmount())
  container.remove()
  vi.resetAllMocks()
  vi.unstubAllGlobals()
})

it('stays idle until a question is submitted, then announces the answer and sources', async () => {
  const asked = deferredReply()
  vi.mocked(askAssistant).mockReturnValue(asked.promise)
  await mount()
  expect(container.querySelector('textarea')).not.toBeNull()
  expect(askAssistant).not.toHaveBeenCalled()
  expect(button(question)).toBeUndefined()
  await act(async () => button('Paladin Resource')?.click())
  const input = container.querySelector('textarea')!
  expect(document.activeElement).toBe(input)
  expect(input.value).toBe('What resource does Paladin use?')
  await act(async () => button('Mage Armor')?.click())
  expect(input.value).toBe('What armor does Mage wear?')
  expect(askAssistant).not.toHaveBeenCalled()

  await setQuestion(question)
  await submit()
  expect(conversation()).toContain('Checking WoWiki records')
  expect(button('Sending…')?.disabled).toBe(true)
  expect(container.querySelector('[aria-label="Example questions"]')).toBeNull()
  await submit()
  expect(askAssistant).toHaveBeenCalledExactlyOnceWith(question, expect.any(AbortSignal))

  await act(async () => asked.resolve(answer))
  expect(conversation()).toContain(answer.answer)
  expect(input.value).toBe('')
  expect(container.querySelector('[aria-label="Example questions"]')).toBeNull()
  expect(container.querySelector('a[href="/database/classes?record=1"]')?.textContent).toContain('Warrior')
  expect(container.querySelector('[aria-label="Sources"]')?.textContent).toContain('Resource')
})

it.each([
  ['needs_clarification', 'Which class?', 'standalone question'],
  ['insufficient_evidence', 'There is no level information.', 'Browse classes'],
] as const)('helps the player recover from %s without adding a citation', async (response, message, guidance) => {
  vi.mocked(askAssistant).mockResolvedValue({ status: response, answer: message, sources: [] })
  await mount()
  await setQuestion(question)
  await submit()
  expect(conversation()).toContain(message)
  expect(container.textContent).toContain(guidance)
  expect(container.querySelector('[aria-label="Sources"]')).toBeNull()
})

it.each([
  [502, 'temporarily unavailable'],
  [429, 'assistant is busy'],
  [400, '1 to 500 characters'],
])('preserves the question on HTTP %s and retries manually', async (code, message) => {
  vi.mocked(askAssistant).mockRejectedValueOnce(new HttpError('Server response', code)).mockResolvedValueOnce(answer)
  await mount()
  const input = container.querySelector('textarea')!
  await setQuestion(question)
  await submit()
  expect(conversation()).toContain(message)
  expect(input.value).toBe(question)
  expect(button('Try again')).toBeDefined()
  await act(async () => button('Try again')?.click())
  expect(conversation()).toContain(answer.answer)
  expect(askAssistant).toHaveBeenCalledTimes(2)
})

it('validates blank questions locally and aborts a pending answer on navigation', async () => {
  const pending = deferredReply()
  vi.mocked(askAssistant).mockReturnValue(pending.promise)
  const router = await mount()
  await submit()
  expect(container.querySelector('[role="alert"]')?.textContent).toContain('1 to 500 characters')
  expect(container.querySelector('[aria-label="Example questions"]')).not.toBeNull()
  expect(askAssistant).not.toHaveBeenCalled()

  await setQuestion(question)
  await submit()
  const signal = vi.mocked(askAssistant).mock.calls[0][1]
  await act(async () => router.navigate('/?record=2'))
  expect(signal.aborted).toBe(true)
  await act(async () => pending.resolve(answer))
  expect(conversation()).not.toContain(answer.answer)
  expect(button('Send')?.disabled).toBe(false)
})

it('keeps earlier turns visible and sends each new question on its own', async () => {
  const second = 'Which class are you asking about?'
  vi.mocked(askAssistant).mockResolvedValueOnce(answer).mockResolvedValueOnce({ status: 'needs_clarification', answer: second, sources: [] })
  await mount()
  await setQuestion(question)
  await submit()
  await setQuestion('What armor does it use?')
  await submit()

  expect(conversation()).toContain(question)
  expect(conversation()).toContain(answer.answer)
  expect(conversation()).toContain(second)
  expect(askAssistant).toHaveBeenLastCalledWith('What armor does it use?', expect.any(AbortSignal))
})

async function mount() {
  const router = createMemoryRouter([{ path: '/', element: <ClassAssistant /> }])
  await act(async () => root.render(<RouterProvider router={router} />))
  return router
}

async function setQuestion(value: string) {
  const input = container.querySelector('textarea')!
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(input, value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

async function submit() {
  await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
}

function button(name: string) {
  return [...container.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === name)
}

function conversation() {
  return container.querySelector('[role="log"]')?.textContent
}

function deferredReply() {
  let resolve!: (reply: AssistantReply) => void
  const promise = new Promise<AssistantReply>((complete) => { resolve = complete })
  return { promise, resolve }
}

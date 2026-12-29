import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { HttpError } from '../../shared/api/http'
import { askAssistant, questionLimit, type AssistantReply } from './assistantService'

const fieldLabels: Record<string, string> = { armor: 'Armor', description: 'Description', resource: 'Resource', roles: 'Roles', location: 'Location', levelRange: 'Level range', playerLimit: 'Group size', bosses: 'Bosses', source: 'Source', requiredLevel: 'Required level', rewardOptions: 'Rewards', acquisition: 'Acquisition' }
const examples = [
  { label: 'Paladin Resource', question: 'What resource does Paladin use?' },
  { label: 'Deadmines Bosses', question: 'Which bosses are in Deadmines?' },
  { label: 'Level 35 Quests', question: 'Where should I quest at level 35?' },
  { label: 'Mage Armor', question: 'What armor does Mage wear?' },
  { label: 'Warrior Roles', question: 'What roles can Warrior play?' },
]

type Exchange = { question: string; reply: AssistantReply }
type Attempt = { question: string; error?: string }

export default function ClassAssistant(): JSX.Element {
  const { key: locationKey } = useLocation()
  const id = useId()
  const input = useRef<HTMLTextAreaElement>(null)
  const transcript = useRef<HTMLDivElement>(null)
  const request = useRef<AbortController | null>(null)
  const [question, setQuestion] = useState('')
  const [hasStarted, setHasStarted] = useState(false)
  const [exchanges, setExchanges] = useState<Exchange[]>([])
  const [attempt, setAttempt] = useState<Attempt | null>(null)
  const [validation, setValidation] = useState('')
  const pending = attempt !== null && !attempt.error

  useEffect(() => {
    setAttempt(null)
    return () => {
      request.current?.abort()
      request.current = null
    }
  }, [locationKey])

  useEffect(() => {
    if (transcript.current) transcript.current.scrollTop = transcript.current.scrollHeight
  }, [exchanges, attempt])

  function updateQuestion(value: string) {
    setQuestion(value)
    setValidation('')
    setAttempt(null)
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (request.current) return
    const asked = question.trim()
    if (!asked || question.length > questionLimit) {
      setValidation(`Enter a question of 1 to ${questionLimit} characters.`)
      input.current?.focus()
      return
    }

    const controller = new AbortController()
    request.current = controller
    setHasStarted(true)
    setValidation('')
    setAttempt({ question: asked })
    try {
      const reply = await askAssistant(asked, controller.signal)
      if (controller.signal.aborted) return
      setExchanges((previous) => [...previous, { question: asked, reply }])
      setQuestion('')
      setAttempt(null)
    } catch (failure) {
      if (!controller.signal.aborted) setAttempt({ question: asked, error: assistantError(failure) })
    } finally {
      if (request.current === controller) request.current = null
    }
  }

  return (
    <section className="flex h-[31rem] min-w-0 flex-col border-l border-primary/35 pl-4 sm:pl-5 xl:h-auto xl:[contain:size]" aria-labelledby={`${id}-heading`}>
      <h2 id={`${id}-heading`} className="shrink-0 border-b border-border/70 pb-3 text-lg font-black text-text">WoWiki AI Assistant</h2>

      <div ref={transcript} role="log" aria-label="Conversation" className="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto py-4 pr-2">
        {!hasStarted && <p className="max-w-[90%] text-sm text-muted">Ask about Classic Era classes, dungeons, quests, or where to get an item.</p>}
        {exchanges.map((exchange, index) => <div key={index} className="flex min-w-0 flex-col gap-4">
          <PlayerMessage question={exchange.question} />
          <AssistantMessage reply={exchange.reply} />
        </div>)}
        {attempt && <>
          <PlayerMessage question={attempt.question} />
          <div className="max-w-[94%] self-start text-sm">
            <p className="mb-1 text-xs font-semibold text-muted">Assistant</p>
            <p className={attempt.error ? 'text-danger' : 'text-muted'}>{attempt.error || 'Checking WoWiki records…'}</p>
          </div>
        </>}
      </div>

      <form onSubmit={submit} className="pt-2">
        {!hasStarted && <ul aria-label="Example questions" className="mb-2 flex flex-wrap justify-center gap-1.5 sm:gap-2">
          {examples.map((example) => <li key={example.label}>
            <button type="button" onClick={() => {
              updateQuestion(example.question)
              input.current?.focus()
            }} className="rounded-md border border-primary/30 bg-transparent px-2 py-1 text-xs font-semibold text-primary hover:border-primary/70 hover:text-text focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">{example.label}</button>
          </li>)}
        </ul>}
        <label htmlFor={`${id}-question`} className="sr-only">Your question</label>
        <span id={`${id}-scope`} className="sr-only">Classic Era class, dungeon, quest, and item questions</span>
        <div className="flex items-center gap-2">
          <textarea ref={input} id={`${id}-question`} aria-describedby={`${id}-scope`} aria-invalid={validation ? true : undefined} rows={1} value={question} maxLength={questionLimit} readOnly={pending} placeholder="Ask about Classic Era…" className="h-9 min-w-0 flex-1 resize-none overflow-y-auto rounded-sm border border-border/70 bg-transparent px-3 py-2 text-sm leading-[18px] text-text [scrollbar-color:rgb(var(--color-primary)/0.55)_rgb(var(--color-background))] [scrollbar-width:thin] placeholder:text-muted/70 focus:border-primary focus:outline-none"
            onChange={(event) => updateQuestion(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
                event.preventDefault()
                event.currentTarget.form?.requestSubmit()
              }
            }} />
          <button type="submit" disabled={pending} className="inline-flex h-9 shrink-0 items-center justify-center rounded-sm bg-primary px-3 text-sm font-bold text-background enabled:hover:bg-primary-hover focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary disabled:cursor-wait disabled:opacity-60">
            {pending ? 'Sending…' : attempt?.error ? 'Try again' : 'Send'}
          </button>
        </div>
        {validation && <p role="alert" className="mt-2 text-xs text-danger">{validation}</p>}
      </form>
    </section>
  )
}

function PlayerMessage({ question }: { question: string }) {
  return <div className="max-w-[90%] self-end text-sm leading-5 text-text [overflow-wrap:anywhere]">
    <p className="mb-1 text-right text-xs font-semibold text-primary">You</p>
    <p className="whitespace-pre-wrap">{question}</p>
  </div>
}

function AssistantMessage({ reply }: { reply: AssistantReply }) {
  return <div className="max-w-[94%] self-start text-sm leading-6 text-text [overflow-wrap:anywhere]">
    <p className="mb-1 text-xs font-semibold text-muted">Assistant</p>
    <p className="whitespace-pre-wrap">{reply.answer}</p>
    {reply.status === 'needs_clarification' && <p className="mt-1 text-xs text-muted">Include the missing detail in a new, standalone question.</p>}
    {reply.status === 'insufficient_evidence' && <div className="mt-1 flex flex-wrap gap-x-3 text-xs font-semibold text-primary underline underline-offset-4"><Link to="/database/classes">Browse classes</Link><Link to="/database/dungeons">Browse dungeons</Link></div>}
    {reply.status === 'answered' && <ul aria-label="Sources" className="mt-2 flex flex-wrap gap-x-3 gap-y-1">
      {reply.sources.map((source) => {
        const match = /^(classes|dungeons|quests|items):([\w-]+)$/.exec(source.id)
        if (!match || source.href !== `/database/${match[1]}?record=${match[2]}`) return null
        return <li key={source.id} className="min-w-0 max-w-full"><Link to={source.href} className="block text-xs font-semibold text-primary underline underline-offset-4 hover:text-text focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">{source.title}{' '}<span className="font-normal text-muted">{source.fields.map((field) => fieldLabels[field] ?? field).join(', ')}</span></Link></li>
      })}
    </ul>}
  </div>
}

function assistantError(error: unknown): string {
  if (error instanceof HttpError && error.status === 429) return 'The assistant is busy. Try again shortly.'
  if (error instanceof HttpError && error.status === 400) return `Enter a question of 1 to ${questionLimit} characters.`
  return 'The assistant is temporarily unavailable. You can still browse the game database.'
}

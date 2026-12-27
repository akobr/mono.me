// The comparison of two recordings on the page: both videos under one clock, the steps with what became of each, what
// the tests were given, and the differences of the step on the screen, which follows the videos. compare-load.js chooses,
// reads and compares; this shows it, and picture-view.js what differs in the pictures. The page (player.js) owns the address and what else it shows.
import { createClock, Sides } from './compare-clock.js'
import { comparisonNotices, guessText } from './compare-load.js'
import { countsText, detailNodes, givenNodes, isChange, nameOfRow, rowItems, segmentItems, sideChips, statusNode, statusOf, updateRow, updateSegment } from './compare-panels.js'
import { createDuet } from './compare-play.js'
import { byId, element, link, reveal } from './dom.js'
import { titleOf } from './panels.js'
import { createPictureView } from './picture-view.js'
import { isStepKey } from './recording-link.js'
import { RepositoryUrl, formatTime, linksOf, stepKeyOf, testNameOf } from './recording-set.js'
import { fileOf, lengthOf } from './recording.js'
import { createSettings } from './settings.js'

const Layouts = ['side-by-side', 'stacked']
const Words = { older: 'Older', newer: 'Newer' }

const isShownStep = key => isStepKey(String(key).replace(/^older-/, ''))

// The view. onPick(keys) asks for another pair, { newer, older }; onAlone(side, step) for one recording by itself; onMove()
// says that the viewer went to another step.
export function createComparison({ onPick, onAlone, onMove }) {
  const list = byId('compare-steps')
  const segments = byId('compare-segments')
  const slider = byId('compare-position')
  const settings = createSettings('recording-player.compare', { layout: 'side-by-side', together: true, captions: true, changesOnly: false, highlight: true, threshold: 1 }, { allowed: { layout: Layouts, threshold: value => value >= 0 && value <= 100 } })
  const duet = createDuet({ older: byId('video-older'), newer: byId('video-newer') }, {
    onPosition: renderPosition,
    onPicture: (side, ms) => pictures.follow(side, ms),
    onState: renderPlaying,
    onLength: learnLength,
    onError: side => tell(side, 'The video cannot be played in this browser (a WebM with VP8: Chrome, Edge, Firefox or Safari 15 and later).'),
  })

  const pictures = createPictureView({
    settings,
    onChange() {
      const { rows, clock, chosen } = shown
      rows.forEach((row, index) => updateRow(list.children[index], row))
      for (const segment of segments.querySelectorAll('[data-row]')) {
        updateSegment(segment, rows[segment.dataset.row], clock.startOf(segment.dataset.row))
      }

      if (chosen >= 0) {
        byId('compare-details').querySelector('h2 .status').replaceWith(statusNode(rows[chosen]))
        tellRow(rows[chosen])
      }
    },
  })

  // The comparison on the page: loadComparison's result with its entries, the clock, the row of the time and the chosen
  // one, which differ for a row whose time is not known, and the side that waits in a step that it does not have.
  let shown = null
  // What loads for it, as long as it is on the page, whatever the viewer chooses meanwhile.
  let loading = new AbortController()

  const status = text => {
    const node = byId('compare-status')
    if (node.textContent !== text) {
      node.textContent = text
    }
  }

  const tellRow = row => status(`${nameOfRow(row)}: ${statusOf(row)}`)

  // Why a side shows no picture, in its place.
  function tell(side, text) {
    byId(`told-${side}`).textContent = text ?? ''
    byId(`told-${side}`).hidden = !text
  }

  // ---- The time ----

  function renderPlaying() {
    byId('compare-play').textContent = duet.playing ? 'Pause' : 'Play'
  }

  function renderPosition(position) {
    if (!shown) {
      return
    }

    const { clock, rows } = shown
    const { times } = duet
    slider.value = String(Math.round(position))
    shown.playhead.style.left = `${clock.length > 0 ? Math.min(100, (position / clock.length) * 100) : 0}%`
    const time = Sides.map(side => `${Words[side]} ${formatTime(times[side])}`).join(' · ')
    if (byId('compare-time').textContent !== time) {
      byId('compare-time').textContent = time
      slider.setAttribute('aria-valuetext', time)
    }

    // On its own a video waits for nothing.
    const at = clock.rowAt(position)
    const waiting = duet.together && clock.isTimed && at >= 0 ? Sides.find(side => !rows[at][side]) ?? null : null
    if (waiting !== shown.waiting) {
      shown.waiting = waiting
      for (const side of Sides) {
        byId(`missing-${side}`).hidden = side !== waiting
        byId(`pane-${side}`).classList.toggle('waiting', side === waiting)
      }
    }

    if (at !== shown.at) {
      shown.at = at
      if (at >= 0) {
        choose(at)
      }
    }
  }

  // The length of a recording without a timeline comes from its video.
  function learnLength(side) {
    if (shown && !shown.lengths[side] && duet.panes[side].durationMs > 0) {
      shown.lengths[side] = duet.panes[side].durationMs
      useClock({ keep: true })
    }
  }

  function useClock(options) {
    shown.clock = createClock(shown.rows, shown.lengths)
    duet.use(shown.clock, options)
    slider.max = String(Math.round(shown.clock.length))
    shown.playhead = element('span', { class: 'playhead', 'aria-hidden': 'true' })
    segments.replaceChildren(...segmentItems(shown.rows, shown.clock, { onChoose: go }), shown.playhead)
    byId('compare-track').hidden = shown.clock.length === 0
    markChosen()
    renderPosition(duet.position)
  }

  // ---- The steps ----

  function markChosen() {
    for (const node of document.querySelectorAll('#compare [data-row]')) {
      const isChosen = node.dataset.row === String(shown.chosen)
      node.classList.toggle('current', isChosen)
      isChosen ? node.setAttribute('aria-current', 'step') : node.removeAttribute('aria-current')
    }
  }

  // Shows the differences of a row.
  function choose(index) {
    if (index === shown.chosen) {
      return
    }

    shown.chosen = index
    markChosen()
    reveal(byId('compare-list'), list.children[index])
    renderDetails()
    pictures.showRow(index)
    tellRow(shown.rows[index])
  }

  function renderDetails() {
    const { rows, result, chosen } = shown
    const nameOf = key => {
      const row = rows.find(item => item.key === key)
      return !row ? key : row.key.endsWith('preparation') ? 'the preparation' : `step ${(row.newer ?? row.older).caseStep ?? (row.newer ?? row.older).index}`
    }
    const details = byId('compare-details')
    const hadFocus = details.contains(document.activeElement)
    details.replaceChildren(...(chosen < 0 ? [] : detailNodes(rows[chosen], {
      result,
      nameOf,
      eventsOf: (side, step) => shown[side].recording.rows.find(row => row.key === stepKeyOf(step.index))?.events ?? [],
      onSeek: seekSide,
      onChooseKey(key) {
        go(rows.findIndex(row => row.key === key))
        details.querySelector('h2').scrollIntoView({ block: 'nearest' })
      },
    })))
    if (hadFocus) {
      details.querySelector('h2')?.focus({ preventScroll: true })
    }
  }

  // The viewer goes to a row: its differences, and both videos at its start.
  function go(index) {
    if (!shown?.rows[index]) {
      return
    }

    const start = shown.clock.startOf(index)
    if (start !== null) {
      duet.seek(start)
    }

    choose(index)
    onMove()
  }

  function seekSide(side, ms) {
    duet.seek(shown.clock.isTimed ? shown.clock.positionOf(side, ms) : ms)
    onMove()
  }

  // The next row in a direction, -1 for none. One that a video playing on its own does not have is passed over: the page
  // follows that video, which would go on at once in the row after it. After its last one it stops, so those are not.
  function nextRow(delta, isWanted = () => true) {
    const side = shown.clock.isTimed ? duet.leading : null
    const last = side ? shown.rows.findLastIndex(row => row[side]) : -1
    const isPassed = index => index < last && !shown.rows[index][side]
    for (let index = shown.chosen + delta; index >= 0 && index < shown.rows.length; index += delta) {
      if (isWanted(shown.rows[index]) && !isPassed(index)) {
        return index
      }
    }

    return -1
  }

  // At either end the step on the screen starts again.
  function moveStep(delta) {
    const index = nextRow(delta)
    go(index < 0 ? Math.max(0, shown.chosen) : index)
  }

  const moveChange = delta => go(nextRow(delta, isChange))

  // The marks over the pictures that stand still.
  function followPictures() {
    for (const side of Sides) {
      pictures.follow(side, duet.panes[side].timeMs)
    }
  }

  // ---- The page ----

  function applySettings() {
    byId('compare-pair').className = `pair ${settings.layout}`
    byId('compare-layout').value = settings.layout
    byId('compare-together').checked = settings.together
    byId('compare-captions').checked = settings.captions
    byId('compare-changes').checked = settings.changesOnly
    byId('compare-highlight').checked = settings.highlight
    byId('compare-threshold').value = String(settings.threshold)
    list.classList.toggle('changes-only', settings.changesOnly)
    duet.together = settings.together
    for (const side of Sides) {
      duet.panes[side].captions = settings.captions
    }

    renderPlaying()
  }

  function renderHeading() {
    const { newer, older, guess, entries, place, rows, result } = shown
    const title = titleOf(newer.recording.timeline ? newer.recording : older.recording)
    byId('compare-title').textContent = title
    document.title = `${title} · Comparison · Recording player`
    byId('compare-subtitle').textContent = testNameOf((newer.recording.timeline ?? older.recording.timeline)?.test) ?? ''
    const links = Sides.map(side => (shown[side].recording.timeline ? linksOf(shown[side].recording.timeline) : null))
    const commits = Sides.map(side => String(shown[side].recording.timeline?.run?.commit ?? ''))
    const areCommits = links.every(item => item?.commit) && commits[0] !== commits[1]
    byId('compare-chips').replaceChildren(
      ...(links[1] ?? links[0])?.cases.map(item => link(item, 'chip case')) ?? [],
      ...(areCommits ? [link({ label: `Commits ${links[0].commit.label}…${links[1].commit.label}`, url: `${RepositoryUrl}/compare/${commits[0].toLowerCase()}...${commits[1].toLowerCase()}` }, 'chip')] : []))
    byId('compare-copy').hidden = !place
    byId('compare-copied').textContent = ''
    byId('compare-guess').textContent = guess ? guessText(guess) : ''
    byId('compare-guess').hidden = !guess
    const notices = comparisonNotices(shown)
    byId('compare-notice').textContent = notices.join(' ')
    byId('compare-notice').hidden = notices.length === 0
    byId('compare-given').replaceChildren(...givenNodes(result))
    byId('compare-counts').textContent = rows.length > 0 ? `${countsText(rows)}.` : 'Neither recording has steps to compare.'
    for (const side of Sides) {
      byId(`choose-${side}`).replaceChildren(...entries.map(entry => element('option', { value: entry.key }, entry.label)))
      byId(`facts-${side}`).replaceChildren(...sideChips(shown[side]))
    }

    nameSides()
  }

  function nameSides() {
    for (const side of Sides) {
      byId(`choose-${side}`).value = shown[side].entry.key
    }
  }

  // What a terminal showed, as the text of both sides next to each other.
  function renderLogs() {
    const logs = Sides.map(side => shown[side].recording.log)
    byId('compare-logs').hidden = logs.every(log => !log)
    for (const [index, side] of Sides.entries()) {
      byId(`log-${side}`).textContent = logs[index] ?? 'This recording has no log.'
    }
  }

  // The videos and their pictures come last: everything else is there while they load.
  async function openVideos(signal) {
    const files = { older: null, newer: null }
    await Promise.all(Sides.map(async side => {
      const { recording } = shown[side]
      const { video, captions, chapters, size } = recording
      duet.panes[side].open({ size })
      if (!video) {
        tell(side, 'This recording has no video.')
        return
      }

      tell(side, 'Loading the video…')
      try {
        const file = await fileOf(video, { signal })
        signal.throwIfAborted()
        tell(side, null)
        duet.panes[side].open({ file, captions, chapters, size })
        files[side] = file
      } catch (error) {
        if (!signal.aborted) {
          tell(side, `${video.name}: ${error.message}`)
        }
      }
    }))
    if (!signal.aborted) {
      const { rows, clock, older, newer } = shown
      await pictures.read({ rows, clock, sides: { older, newer }, files, row: () => shown.chosen, nameOf: index => nameOfRow(rows[index]) }, { signal })
    }
  }

  const comparison = {
    // Shows what loadComparison gave for the entries, at the row of the step (a key of a link). place is where the link
    // of the comparison points, null for the files of the viewer.
    show(compared, { entries, place = null, step = null }) {
      comparison.close()
      loading = new AbortController()
      const { rows } = compared.result
      shown = { ...compared, entries, place, rows, at: -1, chosen: -1, waiting: null, lengths: Object.fromEntries(Sides.map(side => [side, lengthOf(compared[side].recording)])) }
      renderHeading()
      renderLogs()
      list.replaceChildren(...rowItems(rows, { onChoose: go }))
      useClock()
      applySettings()
      const asked = step ? rows.findIndex(row => row.key === step) : -1
      if (step && asked < 0) {
        const notice = byId('compare-notice')
        notice.textContent = `${notice.textContent} The link names ${step}, which this comparison does not have.`.trim()
        notice.hidden = false
      }

      // Without a step the first change is on the screen, else the first step.
      const first = asked >= 0 ? asked : Math.max(0, rows.findIndex(isChange))
      if (rows.length > 0) {
        const start = shown.clock.startOf(first)
        if (start !== null) {
          duet.seek(start)
        }

        choose(first)
      } else {
        renderDetails()
      }

      openVideos(loading.signal)
    },

    // Another pair that was chosen is not shown: this one stays, and the selects name it again.
    keep() {
      if (shown) {
        nameSides()
      }
    },

    // Leaves the comparison: its videos and what it reads for them.
    close() {
      loading.abort()
      shown = null
      pictures.clear()
      duet.clear()
      renderPlaying()
      for (const side of Sides) {
        tell(side, null)
        byId(`missing-${side}`).hidden = true
        byId(`pane-${side}`).classList.remove('waiting')
      }

      byId('compare-status').textContent = ''
      list.replaceChildren()
      segments.replaceChildren()
      byId('compare-details').replaceChildren()
    },

    // The link of what is on the screen, null for the files of the viewer.
    get link() {
      const key = shown?.rows[shown.chosen]?.key
      return shown?.place
        ? { ...shown.place, mode: 'compare', newer: shown.newer.entry.key, older: shown.older.entry.key, step: key && isShownStep(key) ? key : null }
        : null
    },

    // N and P go from step to step, J and K from change to change, Space plays, "," and "." move by one picture. True for
    // a key that it took.
    press(key) {
      if (pictures.isLarge) {
        return pictures.press(key)
      }

      const act = shown && {
        n: () => moveStep(1),
        p: () => moveStep(-1),
        j: () => moveChange(1),
        k: () => moveChange(-1),
        ' ': () => duet.toggle(),
        ',': () => duet.step(-1),
        '.': () => duet.step(1),
      }[key.toLowerCase()]
      act?.()
      return Boolean(act)
    },
  }

  // ---- The controls ----

  const onClick = (id, act) => byId(id).addEventListener('click', act)
  onClick('compare-play', () => duet.toggle())
  onClick('step-back', () => moveStep(-1))
  onClick('step-on', () => moveStep(1))
  onClick('change-back', () => moveChange(-1))
  onClick('change-on', () => moveChange(1))
  onClick('compare-swap', () => onPick({ newer: shown.older.entry.key, older: shown.newer.entry.key }))
  slider.addEventListener('input', () => duet.seek(Number(slider.value)))
  slider.addEventListener('change', () => onMove())
  byId('compare-speed').addEventListener('change', event => {
    duet.rate = Number(event.target.value)
  })
  byId('compare-layout').addEventListener('change', event => {
    settings.set('layout', event.target.value)
    applySettings()
  })
  for (const [id, name] of [['compare-together', 'together'], ['compare-captions', 'captions'], ['compare-changes', 'changesOnly'], ['compare-highlight', 'highlight']]) {
    byId(id).addEventListener('change', event => {
      settings.set(name, event.target.checked)
      applySettings()
      if (name === 'highlight') {
        pictures.apply()
        followPictures()
      }
    })
  }

  byId('compare-threshold').addEventListener('change', event => {
    settings.set('threshold', event.target.valueAsNumber)
    applySettings()
    pictures.apply()
    followPictures()
  })

  for (const side of Sides) {
    onClick(`open-${side}`, () => {
      const { entry, recording } = shown[side]
      const row = shown.rows[shown.chosen]?.[side]
      const step = !row || row.index === null ? null : stepKeyOf(row.index)
      // A step of the output model is none of the recording by itself, which then opens at its start.
      onAlone(entry.key, recording.rows.some(({ key }) => key === step) ? step : null)
    })
    byId(`choose-${side}`).addEventListener('change', () => {
      onPick({ newer: byId('choose-newer').value, older: byId('choose-older').value })
    })
    onClick(`video-${side}`, event => {
      if (duet.together) {
        event.preventDefault()
        duet.toggle()
      }
    })
  }

  return comparison
}

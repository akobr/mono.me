// The links to recordings: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { LinkForms, helperCommand, helperLink, isStepKey, linkOf, linkedCase, parseLink } from '../public/tools/recording-player/recording-link.js'

const [newer, older] = ['20261224-3e91e25', '20261208-2b20650']
const play = (project, caseId, set = null, step = null) => ({ project, caseId, mode: 'play', set, step })
const compare = (project, caseId, sets = [null, null], step = null) => ({ project, caseId, mode: 'compare', newer: sets[0], older: sets[1], step })

describe('links to recordings', () => {
  it('reads and writes every form', () => {
    const forms = {
      '#2SP/TC-166': play('2SP', '166'),
      [`#2SP/TC-166/${newer}`]: play('2SP', '166', newer),
      [`#2SP/TC-166/${newer}/step-3`]: play('2SP', '166', newer, 'step-3'),
      [`#2SP/TC-166/${newer}/preparation`]: play('2SP', '166', newer, 'preparation'),
      '#2SP/TC-166/compare': compare('2SP', '166'),
      '#2SP/TC-166/compare/step-3': compare('2SP', '166', undefined, 'step-3'),
      '#2SP/TC-166/compare/older-preparation': compare('2SP', '166', undefined, 'older-preparation'),
      [`#2SP/TC-166/compare/${newer}/${older}`]: compare('2SP', '166', [newer, older]),
      [`#2SP/TC-166/compare/${newer}/${older}/older-step-7`]: compare('2SP', '166', [newer, older], 'older-step-7'),
      [`#~/SCH-TYP-06/${newer}-two_words`]: play('~', 'SCH-TYP-06', `${newer}-two_words`),
      [`#~/491/compare/${newer}/${older}-${'a'.repeat(120)}`]: compare('~', '491', [newer, `${older}-${'a'.repeat(120)}`]),
      '#My%20project%2F1/TC-2': play('My project/1', '2'),
    }
    for (const [hash, link] of Object.entries(forms)) {
      assert.deepEqual(parseLink(hash), link, hash)
      assert.equal(linkOf(link), hash)
    }

    for (const form of LinkForms) {
      assert.equal(linkOf(parseLink(form)), form)
    }
  })

  it('takes a case of Testiny as people write it, and a case of a store as it is', () => {
    for (const written of ['166', 'TC-166', 'tc166', 'TC-0166']) {
      assert.equal(parseLink(`#1/${written}`).caseId, '166', written)
    }

    assert.equal(parseLink('#~/TC-166').caseId, 'TC-166')
    assert.equal(parseLink('#~/compare').caseId, 'compare')
    assert.deepEqual(parseLink('#2SP/TC-166/'), play('2SP', '166'))
  })

  it('refuses what is no link', () => {
    for (const hash of [
      '', '#', '#2SP', '#/TC-1', '#2SP/', '#2SP/words', '#2SP/TC-0', '#~/-x', '#~/a%2Fb', '#2SP/TC-1/step-3', '#2SP/TC-1/latest', '#2SP/%E0%A4%A',
      `#2SP/TC-1/${newer}/step-x`, `#2SP/TC-1/${newer}/older-step-1`, `#2SP/TC-1/${newer}/step-1/more`,
      `#2SP/TC-1/compare/${newer}`, `#2SP/TC-1/compare/${newer}/step-1`, `#2SP/TC-1/compare/${newer}/${older}/x`, '#2SP/TC-1/compare/x',
    ]) {
      assert.equal(parseLink(hash), null, hash)
    }
  })

  it('names the case, the helper and its command', () => {
    assert.equal(linkedCase(play('2SP', '166')), 'TC-166 of 2SP')
    assert.equal(linkedCase(play('~', 'SCH-TYP-06')), 'SCH-TYP-06')
    assert.equal(helperLink(play('2SP', '166', newer)), `http://localhost:4180/tools/recording-player/#2SP/TC-166/${newer}`)
    assert.equal(helperCommand(play('2SP', '166')), 'npm run player')
    assert.match(helperCommand(play('~', 'SCH-TYP-06')), /--store folder:/)
  })

  it('takes only the rows of a timeline as steps', () => {
    assert.deepEqual(['preparation', 'step-1', 'chapter-1', 'older-step-1', null].map(isStepKey), [true, true, false, false, false])
  })
})

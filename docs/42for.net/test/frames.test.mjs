// Where a video is read that has to seek: node --test "test/*.test.mjs".
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { seekTimesOf } from '../public/tools/recording-player/frames.js'

describe('the times to which a video seeks', () => {
  it('are a fifth of a second apart without steps', () => {
    assert.deepEqual(seekTimesOf(1000), [0, 200, 400, 600, 800])
  })

  it('are as close as frames near the end of each step, in order and once each', () => {
    const times = seekTimesOf(10_000, [3000, 3500, Infinity])
    assert.deepEqual(times, [...new Set(times)].sort((left, right) => left - right))
    const isClose = (from, to) => Array.from({ length: (to - from) / 40 }, (_, index) => from + 40 * index).every(ms => times.includes(ms))
    assert.ok(isClose(2200, 3700), 'around two ends that are near each other')
    assert.ok(isClose(9200, 10_000), 'before the end of the video')
    assert.deepEqual(times.filter(ms => ms > 4000 && ms < 9000), Array.from({ length: 24 }, (_, index) => 4200 + 200 * index))
    assert.ok(times.every(ms => ms >= 0 && ms < 10_000))
  })
})

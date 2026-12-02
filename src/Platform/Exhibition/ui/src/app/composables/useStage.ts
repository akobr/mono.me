import { onScopeDispose } from 'vue'
import { useStageStore } from '@/stores/stage'

/**
 * The stage, watched for as long as the calling component lives: GET /api/stage every three seconds, under the same
 * pause as every other poll. The scenario pages and the wizard's last step call it; an application's page does not,
 * and learns from its own backend whether a run is on stage.
 */
export function useStage() {
  const stage = useStageStore()
  onScopeDispose(stage.attach())
  return stage
}

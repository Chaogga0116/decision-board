import { mount } from '@vue/test-utils'
import { expect, it } from 'vitest'

it('測試環境可用', () => expect(mount({ template: '<p>好</p>' }).text()).toBe('好'))

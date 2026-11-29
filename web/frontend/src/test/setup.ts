// 测试环境兜底：Node 自带的 localStorage 存根没有 setItem，
// 会覆盖 jsdom 的实现，导致 zustand persist 初始化失败。此处显式提供内存实现。
const memory = new Map<string, string>()

const memoryStorage: Storage = {
  get length() {
    return memory.size
  },
  clear: () => memory.clear(),
  getItem: (key: string) => memory.get(key) ?? null,
  key: (index: number) => [...memory.keys()][index] ?? null,
  removeItem: (key: string) => {
    memory.delete(key)
  },
  setItem: (key: string, value: string) => {
    memory.set(key, String(value))
  },
}

Object.defineProperty(globalThis, 'localStorage', {
  value: memoryStorage,
  configurable: true,
  writable: true,
})

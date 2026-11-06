import { ref } from "vue";
const items = ref<{ id: number; text: string; error: boolean }[]>([]);
let id = 0;
export function useToast() {
  function show(text: string, error = false) {
    const n = ++id;
    items.value.push({ id: n, text, error });
    setTimeout(
      () => (items.value = items.value.filter((x) => x.id !== n)),
      3500,
    );
  }
  return { items, show };
}

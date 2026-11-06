import { defineStore } from "pinia";
import { ref } from "vue";
import { getApiConfig, setApiConfig } from "../api/client";
export const useSession = defineStore("session", () => {
  const configured = ref(false),
    connected = ref(false);
  function initialize() {
    configured.value = getApiConfig().configured;
  }
  function configure(url: string, key: string) {
    setApiConfig(url, key);
    configured.value = !!url && !!key;
    connected.value = false;
  }
  function markConnected(v: boolean) {
    connected.value = v;
  }
  return { configured, connected, initialize, configure, markConnected };
});

<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { RouterLink, RouterView, useRoute } from "vue-router";
import {
  Activity,
  KeyRound,
  LayoutDashboard,
  Menu,
  Server,
  Settings,
  ShieldCheck,
  Users,
  FileArchive,
} from "@lucide/vue";
import { useSession } from "./stores/session";
const s = useSession(),
  r = useRoute(),
  open = ref(false);
onMounted(() => s.initialize());
const links = [
  ["/dashboard", "Dashboard", LayoutDashboard],
  ["/servers", "Servers", Server],
  ["/access-keys", "Access Keys", KeyRound],
  ["/users", "Users", Users],
  ["/settings", "Settings", Settings],
  ["/operations", "Logs & Archives", FileArchive],
] as const;
const title = computed(
  () =>
    ({
      dashboard: "Dashboard",
      servers: "Outline servers",
      "access-keys": "Access keys",
      users: "Users",
      settings: "Settings",
      operations: "Logs & Archives",
    })[r.path.split("/").filter(Boolean)[0] || "dashboard"],
);
</script>
<template>
  <div>
    <header class="topbar">
      <button
        class="mobile-menu"
        aria-label="Toggle navigation"
        @click="open = !open"
      >
        <Menu :size="19" /></button
      ><RouterLink class="brand" to="/dashboard"
        ><span class="mark"><ShieldCheck :size="18" /></span>Central
        VPN</RouterLink
      >
      <div class="top-status">
        <i class="dot" :class="s.connected ? 'good' : ''"></i
        >{{ s.connected ? "API connected" : "API not connected" }}
      </div>
    </header>
    <div class="frame">
      <aside class="sidebar" :class="{ shown: open }">
        <p class="nav-caption">CONTROL</p>
        <RouterLink
          v-for="[to, label, icon] in links"
          :key="to"
          :to="to"
          class="nav-link"
          active-class="selected"
          @click="open = false"
          ><component :is="icon" :size="17" />{{ label }}</RouterLink
        >
        <div class="side-foot"><Activity :size="15" /> Management console</div>
      </aside>
      <main class="main">
        <div class="page-heading">
          <div>
            <p class="eyebrow">CENTRAL VPN CONTROLLER</p>
            <h1>{{ title }}</h1>
          </div>
          <span class="session-label"
            ><i class="dot" :class="s.connected ? 'good' : ''"></i
            >{{ s.connected ? "Connected" : "Session" }}</span
          >
        </div>
        <RouterView />
        <footer>
          Central API control plane <span>·</span> Browser communicates only
          with Central API
        </footer>
      </main>
    </div>
  </div>
</template>

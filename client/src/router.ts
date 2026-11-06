import { createRouter, createWebHistory } from "vue-router";
import Page from "./views/Page.vue";
export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: "/", redirect: "/dashboard" },
    { path: "/:pathMatch(.*)*", component: Page },
  ],
});

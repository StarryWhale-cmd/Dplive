const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('storyApi', {
  // 选择带来的效果：{bond, expr, say}
  effect: (p) => ipcRenderer.send('pet:storyEffect', p || {}),
  close: () => ipcRenderer.send('pet:closeStory'),
  drag: (dx, dy) => ipcRenderer.send('pet:storyDrag', { dx, dy }),
});

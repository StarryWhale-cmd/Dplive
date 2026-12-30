namespace DeskPet
{
    /// <summary>聊天会话全局状态：供睡眠/气泡/戳/待机池等守卫读取，不改变各组件自身设置。</summary>
    public static class ChatSessionState
    {
        public static bool Active { get; private set; }

        public static void SetActive(bool active)
        {
            Active = active;
        }
    }
}

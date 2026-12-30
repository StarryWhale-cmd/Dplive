using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet.Story
{
    public sealed class StoryWorkbenchTemplate
    {
        public string Id;
        public string Name;
        public string Description;
    }

    public static class StoryWorkbenchTemplates
    {
        public static readonly StoryWorkbenchTemplate[] All =
        {
            new StoryWorkbenchTemplate { Id = "linear", Name = "线性短篇", Description = "3 段、多屏与默认结局" },
            new StoryWorkbenchTemplate { Id = "branch", Name = "两选项分支", Description = "羁绊/表情/台词/两结局" },
            new StoryWorkbenchTemplate { Id = "multi", Name = "多结局短篇", Description = "goodAt=4 与隐藏结局" }
        };

        public static StoryDraft Build(string id)
        {
            switch (id)
            {
                case "linear": return Linear();
                case "branch": return Branch();
                case "multi": return Multi();
                default: return Linear();
            }
        }

        private static StoryDraft Linear()
        {
            var draft = new StoryDraft { Title = "线性短篇", Start = "s1", HasGoodAt = true, GoodAt = 9 };
            var s1 = new StoryDraftNode
            {
                Id = "s1",
                Pages = new List<string>
                {
                    "第一屏：傍晚的风吹进窗里，她把杯子轻轻放下。",
                    "第二屏：她抬头看向你，问今天过得怎么样。"
                }
            };
            var s2 = new StoryDraftNode
            {
                Id = "s2",
                Pages = new List<string> { "第二段：你们聊起今天遇到的小事，气氛慢慢放松下来。" }
            };
            var s3 = new StoryDraftNode
            {
                Id = "s3",
                Pages = new List<string> { "第三段：夜色深了，她把椅子往你这边挪了一点。" }
            };
            draft.Nodes.Add(s1); draft.Nodes.Add(s2); draft.Nodes.Add(s3);
            draft.Endings.Add(new StoryDraftEnding { Id = "good", Title = "好结局", Text = "夜深了，你们约好明天再见。" });
            draft.Endings.Add(new StoryDraftEnding { Id = "normal", Title = "普通结局", Text = "她挥挥手，目送你离开。" });
            return draft;
        }

        private static StoryDraft Branch()
        {
            var draft = new StoryDraft { Title = "两选项分支", Start = "n1", HasGoodAt = true, GoodAt = 9 };
            var n1 = new StoryDraftNode
            {
                Id = "n1", Pages = new List<string> { "她凑近看了看你的脸，等你回答。" },
                HasNext = true, Next = "n2"
            };
            var n2 = new StoryDraftNode
            {
                Id = "n2", Pages = new List<string> { "你打算怎么回答？" },
                Choices = new List<StoryDraftChoice>
                {
                    new StoryDraftChoice { Label = "笑着夸她", Bond = 2, Expr = "脸红", Say = "……你、你怎么突然这么会说话。", Next = "n3" },
                    new StoryDraftChoice { Label = "故意逗她", Bond = 0, Expr = "＞＜", Say = "哼，我才不吃这一套。", Next = "end:normal" }
                }
            };
            var n3 = new StoryDraftNode
            {
                Id = "n3", Pages = new List<string> { "她别过脸去，耳尖却悄悄红了。" },
                HasNext = true, Next = "end:good"
            };
            draft.Nodes.Add(n1); draft.Nodes.Add(n2); draft.Nodes.Add(n3);
            draft.Endings.Add(new StoryDraftEnding { Id = "good", Title = "好结局", Text = "她轻轻靠在你肩上，没有再说话。" });
            draft.Endings.Add(new StoryDraftEnding { Id = "normal", Title = "普通结局", Text = "她瞪了你一眼，转身去收拾杯子。" });
            return draft;
        }

        private static StoryDraft Multi()
        {
            var draft = new StoryDraft { Title = "多结局短篇", Start = "n1", HasGoodAt = true, GoodAt = 4 };
            var n1 = new StoryDraftNode
            {
                Id = "n1", Pages = new List<string> { "她问你，今晚想怎么度过。" },
                Choices = new List<StoryDraftChoice>
                {
                    new StoryDraftChoice { Label = "陪她聊天", Bond = 4, Expr = "", Say = "那你要认真听我说。", Next = "m2" },
                    new StoryDraftChoice { Label = "安静坐着", Bond = 0, Expr = "", Say = "嗯，这样也很好。", Next = "m2" },
                    new StoryDraftChoice { Label = "告诉她一个小秘密", Bond = 2, Expr = "脸红", Say = "……这个秘密，我只告诉你。", Next = "end:secret" }
                }
            };
            var m2 = new StoryDraftNode
            {
                Id = "m2", Pages = new List<string> { "时间慢慢过去，她抱着膝盖坐在你身边。" }
            };
            draft.Nodes.Add(n1); draft.Nodes.Add(m2);
            draft.Endings.Add(new StoryDraftEnding { Id = "good", Title = "好结局", Text = "她打了个哈欠，靠着你睡着了。" });
            draft.Endings.Add(new StoryDraftEnding { Id = "normal", Title = "普通结局", Text = "夜风有点凉，你们起身回屋。" });
            draft.Endings.Add(new StoryDraftEnding { Id = "secret", Title = "隐藏结局", Text = "她愣了一下，然后把你的手攥得更紧。" });
            return draft;
        }
    }
}

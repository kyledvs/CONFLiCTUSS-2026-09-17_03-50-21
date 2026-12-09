using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class KillScoreboard : MonoBehaviour
    {
        [SerializeField] private GameObject panel;
        [SerializeField] private TMPro.TextMeshProUGUI entries;
        [SerializeField] private TMPro.TextMeshProUGUI coinBalanceText;
        [SerializeField] private float refreshInterval = 0.25f;
        private int previousCoins = -1;
        private readonly List<NetworkBallController> players = new List<NetworkBallController>();
        private readonly StringBuilder builder = new StringBuilder(256);
        private string previousText;
        private float nextRefresh;

        private void Update()
        {
            bool connected = Mirror.NetworkClient.active && Mirror.NetworkClient.isConnected;
            if (panel != null && panel.activeSelf != connected) panel.SetActive(connected);
            if (!connected || entries == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + refreshInterval;
            RefreshScores();
        }

        public void RefreshScores()
        {
            var localIdentity = Mirror.NetworkClient.localPlayer;
            var localPlayer = localIdentity != null ? localIdentity.GetComponent<NetworkBallController>() : null;
            int balance = localPlayer != null ? localPlayer.Coins : 0;
            if (coinBalanceText != null && balance != previousCoins)
            {
                previousCoins = balance;
                coinBalanceText.SetText("Coin: {0}", balance);
            }
            if (entries == null) return;
            players.Clear();
            foreach (var identity in Mirror.NetworkClient.spawned.Values)
            {
                if (identity != null && identity.TryGetComponent<NetworkBallController>(out var player)) players.Add(player);
            }
            players.Sort((a, b) => a.Kills != b.Kills ? b.Kills.CompareTo(a.Kills) : a.netId.CompareTo(b.netId));
            builder.Clear();
            foreach (var player in players)
            {
                builder.Append(player.isLocalPlayer ? "You" : "Player ").Append(player.isLocalPlayer ? "" : player.netId.ToString());
                builder.Append("<pos=220>").Append(player.Kills).AppendLine();
            }
            if (players.Count == 0) builder.Append("Waiting for players...");
            string text = builder.ToString();
            if (text == previousText) return;
            previousText = text;
            entries.text = text;
        }
    }
}

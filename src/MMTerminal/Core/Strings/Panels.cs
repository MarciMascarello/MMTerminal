namespace MMTerminal.Core;

internal static partial class Strings
{
    /// <summary>Panels: groups of tabs, detachable to their own windows.</summary>
    internal static readonly (string, string, string)[] Panels =
    [
        ("SSH {0}", "SSH {0}", "SSH {0}"),
        ("SHELL {0}", "SHELL {0}", "SHELL {0}"),
        ("Enviar Ctrl+Alt+Del", "Invia Ctrl+Alt+Canc", "Send Ctrl+Alt+Del"),
        ("Fechar sem log-off…", "Chiudi senza disconnettere l'utente…", "Close without signing out…"),
        ("Fechar sem log-off", "Chiudi senza disconnettere l'utente", "Close without signing out"),
        ("Desconectar de \"{0}\" sem sair da sessão?\n\nOs programas continuam rodando no servidor e a sessão fica aberta até você voltar a ela ou ela ser encerrada lá.", "Disconnettersi da \"{0}\" senza uscire dalla sessione?\n\nI programmi continuano a girare sul server e la sessione resta aperta finché non ci torni o non viene chiusa lì.", "Disconnect from \"{0}\" without signing out?\n\nPrograms keep running on the server and the session stays open until you come back to it or it is ended there."),
        ("Desconectar", "Disconnetti", "Disconnect"),
        ("Painel SHELL (terminais locais)", "Pannello SHELL (terminali locali)", "SHELL panel (local terminals)"),
        ("Painel SSH", "Pannello SSH", "SSH panel"),
        ("Painel RDP", "Pannello RDP", "RDP panel"),
        ("RDP {0}", "RDP {0}", "RDP {0}"),
        ("Novo painel", "Nuovo pannello", "New panel"),
        ("Mover para {0}", "Sposta in {0}", "Move to {0}"),
        ("Mover para {0} (cheio)", "Sposta in {0} (pieno)", "Move to {0} (full)"),
        ("Mover para um painel novo", "Sposta in un nuovo pannello", "Move to a new panel"),
        ("Destacar este painel", "Stacca questo pannello", "Detach this panel"),
        ("Devolver o painel para a janela principal", "Riporta il pannello nella finestra principale", "Return the panel to the main window"),
        ("Destacar numa janela própria", "Stacca in una finestra propria", "Detach to its own window"),
        ("Devolver para a janela principal", "Riporta nella finestra principale", "Return to the main window"),
        ("Destacar o painel numa janela própria (outro monitor, tela cheia)", "Stacca il pannello in una finestra propria (altro monitor, schermo intero)", "Detach the panel to its own window (another monitor, full screen)"),
        ("duplo clique", "doppio clic", "double-click"),
        ("Tela cheia", "Schermo intero", "Full screen"),
        ("Painel em tela cheia (numa janela própria)", "Pannello a schermo intero (in una finestra propria)", "Panel full screen (in its own window)"),
        ("Tela cheia (F11)", "Schermo intero (F11)", "Full screen (F11)"),
        ("Sair da tela cheia (F11)", "Esci dallo schermo intero (F11)", "Exit full screen (F11)"),
        ("Sincronizado no MultiExec", "Sincronizzato in MultiExec", "Synced in MultiExec"),
        ("Fechar o painel", "Chiudi il pannello", "Close the panel"),
        ("Fechar o painel e as {0} abas", "Chiudi il pannello e le {0} schede", "Close the panel and its {0} tabs"),
        ("Fechar o painel \"{0}\" e encerrar as {1} sessões dele?", "Chiudere il pannello \"{0}\" e terminare le sue {1} sessioni?", "Close panel \"{0}\" and end its {1} sessions?"),
        ("Renomear painel", "Rinomina pannello", "Rename panel"),
        ("Saindo de {0}…", "Uscita da {0}…", "Signing out of {0}…"),
        ("Saindo das sessões remotas…", "Uscita dalle sessioni remote…", "Signing out of remote sessions…"),
        ("Nome do painel:", "Nome del pannello:", "Panel name:"),
        ("Painel vazio.\nAbra uma sessão, ou mova uma aba para cá (botão direito na aba).", "Pannello vuoto.\nApri una sessione, o sposta qui una scheda (clic destro sulla scheda).", "Empty panel.\nOpen a session, or move a tab here (right-click the tab)."),
        ("⇄ painel sincronizado", "⇄ pannello sincronizzato", "⇄ panel synced"),
        ("painel isolado", "pannello isolato", "panel isolated"),
        ("MultiExec: este painel recebe o que é digitado nos outros painéis sincronizados. Clique para isolar o painel.", "MultiExec: questo pannello riceve ciò che si digita negli altri pannelli sincronizzati. Clic per isolare il pannello.", "MultiExec: this panel receives what is typed in the other synced panels. Click to isolate the panel."),
        ("MultiExec: o que é digitado aqui fica só neste painel. Clique para sincronizar com os outros painéis.", "MultiExec: ciò che si digita qui resta solo in questo pannello. Clic per sincronizzarlo con gli altri pannelli.", "MultiExec: what is typed here stays in this panel. Click to sync it with the other panels."),
    ];
}

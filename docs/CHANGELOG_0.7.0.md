# RiveTT 0.7.0

## Changements

- `list_revit_sessions` et `select_revit_session` permettent de lister les processus Revit et de sélectionner la cible du serveur MCP. La première commande choisit sinon la session la plus récente ; la cible est conservée et sa disparition ne provoque pas de bascule silencieuse.
- Pendant l’ouverture ou le changement de document, les réponses aux dialogues indiquent si Revit les a acceptées. Pour une fenêtre inconnue, RiveTT tente l’annulation quand un résultat d’annulation est utilisable ; une fenêtre générique inconnue ne reçoit pas de réponse arbitraire.
- Si Revit refuse la réponse ou qu’aucune réponse sûre n’est connue, un signal décrit le blocage et le processus concerné sans attendre la fermeture de la fenêtre. L’opération peut rester en cours ; son annulation n’est pas garantie et peut nécessiter une intervention dans Revit.
- Une opération Revit déjà démarrée conserve son emplacement après un délai dépassé ou un blocage, jusqu’à sa fin réelle. Les erreurs de transport ne déclarent plus le modèle inchangé lorsque le résultat est inconnu.

## Vérifications et limites

- Les tests automatisés, la compilation de la solution et la construction de l’installateur sont exécutés pour cette version.
- La sélection entre deux processus Revit, les verrous propres à chaque instance et le traitement des fenêtres bloquantes restent à vérifier sur un poste Revit réel ; scénarios listés dans `CHANGELOG_0.3.0.md` §6.
- Les fenêtres non exposées par l’événement Revit peuvent rester bloquantes ; une annulation à distance n’est pas garantie. Les contrôles d’installation et de mise à jour sur un poste existant restent à effectuer selon `docs/references/protocole-de-recette.md`.

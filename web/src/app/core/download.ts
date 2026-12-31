/** Fait enregistrer un fichier par le navigateur, sous ce nom. */
export function saveFile(content: Blob, name: string): void {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(content);
  link.download = name;
  link.click();
  // Le navigateur a besoin de l'adresse le temps de commencer à enregistrer.
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

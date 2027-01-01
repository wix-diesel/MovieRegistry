function commitBefore(deadline, mutations) {
    const context = getContext();
    const collection = context.getCollection();
    const root = collection.getSelfLink();
    const results = [];
    const cutoff = Date.parse(deadline);

    // サーバーの UTC で受付から確定までの期限を判定する。
    function checkTime() {
        if (Date.now() >= cutoff) {
            throw new Error("USER_MANAGER_DEADLINE");
        }
    }

    function apply(index) {
        checkTime();
        if (index === mutations.length) {
            context.getResponse().setBody(results);
            return;
        }

        const mutation = mutations[index];
        if (mutation.action === "create") {
            if (!collection.createDocument(root, mutation.item, { disableAutomaticIdGeneration: true }, complete)) {
                throw new Error("USER_MANAGER_BUDGET");
            }
        } else {
            const query = {
                query: "SELECT * FROM c WHERE c.id = @id",
                parameters: [{ name: "@id", value: mutation.id }]
            };
            if (!collection.queryDocuments(root, query, {}, (error, documents) => {
                if (error) {
                    complete(error);
                    return;
                }
                if (documents.length !== 1 || (mutation.eTag && documents[0]._etag !== mutation.eTag)) {
                    throw new Error(mutation.id === "guard:state" ? "USER_MANAGER_GUARD_CONFLICT" : "USER_MANAGER_CONFLICT");
                }
                const item = documents[0];
                const options = { etag: item._etag };
                let accepted;
                if (mutation.action === "replace") {
                    accepted = collection.replaceDocument(item._self, mutation.item, options, complete);
                } else if (mutation.action === "delete") {
                    accepted = collection.deleteDocument(item._self, options, complete);
                } else {
                    throw new Error("USER_MANAGER_INVALID_MUTATION");
                }
                if (!accepted) {
                    throw new Error("USER_MANAGER_BUDGET");
                }
            })) {
                throw new Error("USER_MANAGER_BUDGET");
            }
        }

        function complete(error, item) {
            if (error) {
                const code = error.number || error.code;
                if (code === 449 || code === 412 || code === 409) {
                    if (mutation.id === "guard:state") {
                        throw new Error("USER_MANAGER_GUARD_CONFLICT");
                    }
                    if (mutation.reservation && code === 409) {
                        throw new Error("USER_MANAGER_RESERVATION_CONFLICT");
                    }
                    throw new Error("USER_MANAGER_CONFLICT");
                }
                throw error;
            }
            results.push(item ? item._etag : null);
            apply(index + 1);
        }
    }

    apply(0);
}

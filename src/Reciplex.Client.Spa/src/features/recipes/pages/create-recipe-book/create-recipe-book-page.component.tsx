import { NameAndShortDescriptionForm } from "../../components/name-and-short-description-form/name-and-short-description-form.component";
import { useCreateRecipeBookMutation } from "../../hooks/useCreateRecipeBookMutation.hook";
import { useNavigate } from "react-router";
import { makeViewRecipeBookPath } from "../../route-utils";
import { PageHeader } from "../../../core/components/page-header/page-header.component";
import { LoadingIndicator } from "../../../core/components/loading-indicator/loading-indicator.component";
import { BrowserTitle } from "../../../core/components/browser-title/browser-title.component";
import { HttpError } from "../../../core/utils/http-error";

/**
 * Create recipe book page component
 */
export function CreateRecipeBookPage() {
  const { mutateAsync, reset, isError, isPending, error } =
    useCreateRecipeBookMutation();
  const navigate = useNavigate();
  const forbidden = error instanceof HttpError && error.status === 403;

  if (isPending) {
    return <LoadingIndicator />;
  }

  return (
    <>
      <BrowserTitle title="Adding Book" />
      <PageHeader title="Creating New Recipe Book" />
      <NameAndShortDescriptionForm
        legendText="Describe the new recipe book"
        nameLabel="Book Title"
        nameHelpText="Title of the recipe book"
        nameMaxLength={128}
        shortDescriptionHelpText="Concise description of the book's content or purpose"
        shortDescriptionLabel="Book Short Description"
        shortDescriptionMaxLength={256}
        onSuccess={async (data) => {
          const book = await mutateAsync(data);
          navigate(makeViewRecipeBookPath(book.id));
        }}
        onReset={reset}
        pending={isPending}
        showError={isError}
        errorMessage={
          forbidden
            ? "You do not have permission to create books with the current credentials."
            : undefined
        }
        submitText="Create Book"
      />
    </>
  );
}
